#!/usr/bin/env python3
"""
Concurrency test for the double-booking guard.

Registers N patients, then fires N BookAppointment requests for the SAME slot at the same instant.
Exactly one must be confirmed; every other request must receive the SLOT_ALREADY_BOOKED SOAP fault.
Requests that race past the application-level IsBooked check are stopped by PostgreSQL's filtered
unique index IX_Appointments_AvailabilityId_Confirmed (only meaningful against PostgreSQL, not InMemory).
The confirmed appointment is cancelled at the end so the slot is free again.

Usage:  python scripts/concurrency_test.py [base_url] [N]
        python scripts/concurrency_test.py http://localhost:5000 10
"""
import random
import sys
import threading
import urllib.error
import urllib.request
import xml.etree.ElementTree as ET

BASE_URL = (sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5000").rstrip("/")
N = int(sys.argv[2]) if len(sys.argv) > 2 else 10
URL = f"{BASE_URL}/HospitalService.svc"
NS = "http://seng315.group1/hospital"
DOCTOR_ID = 5


def call(operation, inner):
    envelope = (f'<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body>'
                f'<{operation} xmlns="{NS}">{inner}</{operation}></soap:Body></soap:Envelope>')
    request = urllib.request.Request(URL, envelope.encode("utf-8"), {
        "Content-Type": "text/xml; charset=utf-8",
        "SOAPAction": f'"{NS}/IHospitalService/{operation}"',
    })
    try:
        body = urllib.request.urlopen(request, timeout=30).read()
    except urllib.error.HTTPError as error:
        body = error.read()
    return ET.fromstring(body)


def text(root, name):
    node = root.find(f".//{{{NS}}}{name}")
    return node.text if node is not None else None


def main():
    patient_ids = []
    for i in range(N):
        national_id = str(random.randint(10**10, 10**11 - 1))
        root = call("RegisterPatient", f"<patient><FullName>Concurrency Patient</FullName><NationalId>{national_id}</NationalId>"
                                       f"<Phone>05550000000</Phone><Email>race{i}@example.com</Email></patient>")
        patient_ids.append(text(root, "Id"))

    slots = call("GetAvailableSlots", f"<doctorId>{DOCTOR_ID}</doctorId>")
    slot = next(s for s in slots.iter(f"{{{NS}}}DoctorAvailabilityDto") if s.find(f"{{{NS}}}IsBooked").text == "false")
    slot_id = slot.find(f"{{{NS}}}Id").text

    outcomes, appointment_ids = [], []
    barrier = threading.Barrier(N)

    def book(patient_id):
        barrier.wait()  # release all requests at the same moment
        root = call("BookAppointment", f"<request><PatientId>{patient_id}</PatientId><DoctorId>{DOCTOR_ID}</DoctorId>"
                                       f"<AvailabilityId>{slot_id}</AvailabilityId></request>")
        code = text(root, "ErrorCode")
        outcomes.append(code or "CONFIRMED")
        if not code:
            appointment_ids.append(text(root, "Id"))

    threads = [threading.Thread(target=book, args=(pid,)) for pid in patient_ids]
    for t in threads:
        t.start()
    for t in threads:
        t.join()

    summary = {k: outcomes.count(k) for k in sorted(set(outcomes))}
    print(f"Slot #{slot_id}: {N} concurrent BookAppointment requests -> {summary}")

    for appointment_id in appointment_ids:  # tidy up: free the slot again
        call("CancelAppointment", f"<appointmentId>{appointment_id}</appointmentId>")

    ok = summary.get("CONFIRMED") == 1 and summary.get("SLOT_ALREADY_BOOKED") == N - 1
    print("PASS: exactly one booking won." if ok else "FAIL: double booking detected!")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
