#!/usr/bin/env python3
"""
End-to-end smoke test for the Hospital Appointment Service (SOAP + Redis Pub/Sub + PostgreSQL).

Runs a full booking/cancellation scenario against a running backend and checks every layer:
  * API layer       - SOAP 1.1 envelopes, typed SOAP faults for invalid input / business rules
  * Messaging layer - events published to Redis are received by the subscriber (NotificationLogs)
  * Data layer      - state is persisted (slot IsBooked flips, appointment status changes)

Usage:
  python scripts/smoke_test.py                                   # http://localhost:5000
  python scripts/smoke_test.py https://your-api.onrender.com     # deployed backend

Only the Python standard library is used.
"""
import json
import random
import sys
import time
import urllib.error
import urllib.request
import xml.etree.ElementTree as ET

BASE_URL = (sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5000").rstrip("/")
SOAP_URL = f"{BASE_URL}/HospitalService.svc"
NS = "http://seng315.group1/hospital"
SOAP_ENV = "http://schemas.xmlsoap.org/soap/envelope/"

results = []


class SoapFault(Exception):
    def __init__(self, code, message):
        super().__init__(f"[{code}] {message}")
        self.code = code
        self.message = message


def esc(value):
    return (str(value).replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
            .replace('"', "&quot;").replace("'", "&apos;"))


def call(operation, inner_xml=""):
    envelope = (f'<?xml version="1.0" encoding="utf-8"?>'
                f'<soap:Envelope xmlns:soap="{SOAP_ENV}"><soap:Body>'
                f'<{operation} xmlns="{NS}">{inner_xml}</{operation}>'
                f'</soap:Body></soap:Envelope>')
    request = urllib.request.Request(SOAP_URL, data=envelope.encode("utf-8"), method="POST", headers={
        "Content-Type": "text/xml; charset=utf-8",
        "SOAPAction": f'"{NS}/IHospitalService/{operation}"',
    })
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            body = response.read()
    except urllib.error.HTTPError as error:  # SOAP 1.1 faults travel as HTTP 500
        body = error.read()

    root = ET.fromstring(body)
    fault = root.find(f".//{{{SOAP_ENV}}}Fault")
    if fault is not None:
        code = fault.findtext(f".//{{{NS}}}ErrorCode") or fault.findtext("faultcode")
        raise SoapFault(code, fault.findtext("faultstring"))
    return root.find(f".//{{{NS}}}{operation}Result")


def field(element, name):
    return element.findtext(f"{{{NS}}}{name}")


def items(result, name):
    return result.findall(f"{{{NS}}}{name}")


def check(name, condition, detail=""):
    results.append((name, bool(condition), detail))
    mark = "PASS" if condition else "FAIL"
    print(f"  [{mark}] {name}" + (f"  ->  {detail}" if detail else ""))
    return condition


def expect_fault(name, expected_code, operation, inner_xml=""):
    try:
        call(operation, inner_xml)
        check(name, False, "expected a SOAP fault but the call succeeded")
    except SoapFault as fault:
        check(name, fault.code == expected_code, f"{fault.code}: {fault.message}")


def wait_for_notification(event_type, appointment_id, timeout=8.0):
    deadline = time.time() + timeout
    while time.time() < deadline:
        for n in items(call("GetRecentNotifications", "<count>30</count>"), "NotificationDto"):
            payload = json.loads(field(n, "MessagePayload") or "{}")
            if payload.get("EventType") == event_type and payload.get("AppointmentId") == appointment_id:
                return field(n, "Channel")
        time.sleep(0.5)
    return None


def main():
    print(f"Smoke test against {SOAP_URL}\n")

    with urllib.request.urlopen(f"{BASE_URL}/health", timeout=60) as response:
        check("Health endpoint responds", response.status == 200)

    wsdl = urllib.request.urlopen(f"{SOAP_URL}?wsdl", timeout=30).read().decode("utf-8")
    check("WSDL is published", "wsdl:definitions" in wsdl and "BookAppointment" in wsdl)

    print("\nAPI + Data layer")
    doctors = items(call("GetAllDoctors"), "DoctorDto")
    check("GetAllDoctors returns seeded doctors", len(doctors) >= 4, f"{len(doctors)} doctors")
    departments = {field(d, "Department") for d in doctors}
    check("Doctors span 4 departments", {"Cardiology", "Neurology", "Orthopedics", "Dermatology"} <= departments)
    doctor_id = int(field(doctors[0], "Id"))

    national_id = str(random.randint(10_000_000_000, 99_999_999_999))
    patient_xml = (f"<patient><FullName>Smoke Test Hastası Çağrı</FullName><NationalId>{national_id}</NationalId>"
                   f"<Phone>+90 555 123 45 67</Phone><Email>smoke.{national_id}@example.com</Email></patient>")
    patient = call("RegisterPatient", patient_xml)
    patient_id = int(field(patient, "Id"))
    check("RegisterPatient persists a patient (UTF-8 name round-trips)",
          patient_id > 0 and field(patient, "FullName") == "Smoke Test Hastası Çağrı", f"patient #{patient_id}")

    expect_fault("Duplicate National ID is rejected", "DUPLICATE_NATIONAL_ID", "RegisterPatient", patient_xml)
    expect_fault("Malformed patient input is rejected", "VALIDATION_ERROR", "RegisterPatient",
                 "<patient><FullName></FullName><NationalId>12AB</NationalId><Phone>1</Phone><Email>nope</Email></patient>")

    slots = items(call("GetAvailableSlots", f"<doctorId>{doctor_id}</doctorId>"), "DoctorAvailabilityDto")
    free = [s for s in slots if field(s, "IsBooked") == "false"]
    check("GetAvailableSlots returns free slots", len(free) > 0, f"{len(free)} free of {len(slots)}")
    slot_id = int(field(free[0], "Id"))

    booking_xml = (f"<request><PatientId>{patient_id}</PatientId><DoctorId>{doctor_id}</DoctorId>"
                   f"<AvailabilityId>{slot_id}</AvailabilityId><Notes>Smoke test booking</Notes></request>")
    appointment = call("BookAppointment", booking_xml)
    appointment_id = int(field(appointment, "Id"))
    check("BookAppointment confirms", field(appointment, "Status") == "Confirmed", f"appointment #{appointment_id}")

    expect_fault("Double booking is rejected", "SLOT_ALREADY_BOOKED", "BookAppointment", booking_xml)

    slots = items(call("GetAvailableSlots", f"<doctorId>{doctor_id}</doctorId>"), "DoctorAvailabilityDto")
    booked = next(s for s in slots if int(field(s, "Id")) == slot_id)
    check("Slot is persisted as booked", field(booked, "IsBooked") == "true")

    mine = items(call("GetPatientAppointments", f"<nationalId>{national_id}</nationalId>"), "AppointmentDto")
    check("GetPatientAppointments lists the booking", any(int(field(a, "Id")) == appointment_id for a in mine))

    print("\nMessaging layer (Redis Pub/Sub -> subscriber -> NotificationLogs)")
    channel = wait_for_notification("AppointmentConfirmed", appointment_id)
    check("Confirmed event delivered asynchronously", channel == "appointments:confirmed", f"channel={channel}")

    print("\nCancellation")
    cancelled = call("CancelAppointment", f"<appointmentId>{appointment_id}</appointmentId>")
    check("CancelAppointment sets status Cancelled", field(cancelled, "Status") == "Cancelled")
    expect_fault("Cancelling twice is rejected", "APPOINTMENT_ALREADY_CANCELLED", "CancelAppointment",
                 f"<appointmentId>{appointment_id}</appointmentId>")
    expect_fault("Cancelling a missing appointment is rejected", "APPOINTMENT_NOT_FOUND", "CancelAppointment",
                 "<appointmentId>99999999</appointmentId>")

    slots = items(call("GetAvailableSlots", f"<doctorId>{doctor_id}</doctorId>"), "DoctorAvailabilityDto")
    freed = next(s for s in slots if int(field(s, "Id")) == slot_id)
    check("Slot is released after cancellation", field(freed, "IsBooked") == "false")

    channel = wait_for_notification("AppointmentCancelled", appointment_id)
    check("Cancelled event delivered asynchronously", channel == "appointments:cancelled", f"channel={channel}")

    print("\nOther error handling")
    expect_fault("Unknown doctor is rejected", "DOCTOR_NOT_FOUND", "GetAvailableSlots", "<doctorId>99999</doctorId>")
    expect_fault("Unknown patient cannot book", "PATIENT_NOT_FOUND", "BookAppointment",
                 f"<request><PatientId>99999999</PatientId><DoctorId>{doctor_id}</DoctorId>"
                 f"<AvailabilityId>{slot_id}</AvailabilityId></request>")
    expect_fault("Invalid National ID lookup is rejected", "VALIDATION_ERROR", "GetPatientAppointments",
                 "<nationalId>123</nationalId>")

    passed = sum(1 for _, ok, _ in results if ok)
    print(f"\n{passed}/{len(results)} checks passed.")
    return 0 if passed == len(results) else 1


if __name__ == "__main__":
    sys.exit(main())
