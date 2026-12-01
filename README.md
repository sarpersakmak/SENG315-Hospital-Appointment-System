<div align="center">

# 🏥 Hospital Appointment Service

**A three-layer, event-driven appointment system built on SOAP, Redis Pub/Sub and Entity Framework Core.**

[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![SOAP 1.1](https://img.shields.io/badge/API-SOAP%201.1%20%C2%B7%20CoreWCF-0F766E)](https://github.com/CoreWCF/CoreWCF)
[![Redis](https://img.shields.io/badge/Messaging-Redis%20Pub%2FSub-DC382D?logo=redis&logoColor=white)](https://redis.io/docs/latest/develop/interact/pubsub/)
[![PostgreSQL](https://img.shields.io/badge/Data-EF%20Core%208%20%C2%B7%20PostgreSQL-4169E1?logo=postgresql&logoColor=white)](https://www.npgsql.org/efcore/)
[![Tests](https://img.shields.io/badge/tests-82%20passing-059669)](#-testing)

[**Live demo**](https://sarpersakmak.github.io/SENG315-Hospital-Appointment-System/) ·
[**Live WSDL**](https://hospital-appointment-soap.onrender.com/HospitalService.svc?wsdl) ·
[Architecture](#-architecture) ·
[Getting started](#-getting-started) ·
[SOAP API](#-soap-api) ·
[Deployment](#-deployment)

<sub>SENG 315 – Software Architectures · Fall 2026 · Homework II · Group 1</sub>

</div>

---

## 📋 Overview

Hospital Appointment Service lets a hospital register patients, publish each doctor's working hours as bookable
slots, and book or cancel appointments. Every confirmation and cancellation is broadcast as an event, so other
systems (SMS/e-mail notifiers, reception displays, analytics) can react **without being coupled to the booking code**.

The solution is split into three independently owned layers, each in its own .NET 8 project:

| Layer | Responsibility | Technology | Project |
|---|---|---|---|
| **API** | Integration contract for external systems | SOAP 1.1 + WSDL via **CoreWCF** (`BasicHttpBinding`) | [`src/Hospital.Api`](src/Hospital.Api) |
| **Messaging** | Asynchronous, event-driven notification flow | **Redis Pub/Sub** via StackExchange.Redis | [`src/Hospital.Messaging`](src/Hospital.Messaging) |
| **Data** | Persistence and integrity rules | **EF Core 8** + Npgsql on **PostgreSQL 16** | [`src/Hospital.Data`](src/Hospital.Data) |
| **UI** | Patient-facing single-page app | HTML5 · CSS3 · vanilla JavaScript (no build step) | [`frontend`](frontend) |

## ✨ Features

- **Patient registration** with server-side validation: 11-digit National ID (unique), e-mail, and phone numbers
  checked against the numbering plan of **245 countries** (Google libphonenumber).
- **Doctor directory** across Cardiology, Neurology, Orthopedics and Dermatology.
- **Four weeks of bookable slots** (30-minute slots, Monday–Friday), topped up automatically on every start.
- **Booking & cancellation** with business rules: the slot must exist, belong to the doctor, lie in the future and be
  free; a patient cannot hold two appointments at the same time.
- **Double-booking protection in two places** — a friendly API check *and* a filtered unique index in PostgreSQL that
  stops concurrent requests (verified with 10 parallel bookings: exactly one wins).
- **Typed SOAP faults** (`ErrorCode`, `Message`, `Operation`, `Timestamp`) for every rule violation — no stack traces
  ever leave the server.
- **Event-driven notifications** on `appointments:confirmed` / `appointments:cancelled`; a background subscriber
  records every delivered event in the `NotificationLogs` table.
- **Live UI**: event feed refreshed every 4 s, a SOAP XML inspector showing the raw request/response, and status
  indicators for the API, the database and Redis.

## 🏗 Architecture

<p align="center">
  <img src="assets/architecture.svg" alt="Component and deployment diagram" width="900">
</p>

**Booking flow**

1. The UI (or SoapUI) sends a SOAP `BookAppointment` envelope over HTTPS.
2. The API validates it and EF Core writes the appointment and marks the slot as booked in **one transaction**.
3. Only **after the commit**, the API publishes an `AppointmentConfirmed` event…
4. …with `PUBLISH appointments:confirmed` on Redis.
5. Redis delivers it asynchronously to every subscriber — the SOAP response does not wait for this.
6. `RedisNotificationWorker` (a hosted `BackgroundService`) stores it in `NotificationLogs`; the UI feed shows it.

Project references point one way only — `Api → Messaging → Data` — so each layer can be built and tested on its own.

### Key design decisions

| Decision | Rationale |
|---|---|
| Publish **after** commit | Subscribers never hear about an appointment that was rolled back. |
| Pub/Sub failures are non-fatal | A Redis outage is logged; the booking still succeeds and the subscriber reconnects automatically. |
| `IDbContextFactory`, one short-lived context per call | Thread-safe for the PerCall SOAP service and the singleton background worker. |
| Integrity in the database, not only in code | Unique and filtered unique indexes, check constraints and `RESTRICT` foreign keys protect data under concurrency. |
| Phone numbers stored as E.164 | One canonical format (`+905321112233`) regardless of how the user typed the number. |

## 🧰 Tech stack

| Area | Technology |
|---|---|
| Runtime | .NET 8 (C# 12), ASP.NET Core 8 |
| API | CoreWCF 1.9 (`CoreWCF.Primitives`, `CoreWCF.Http`), SOAP 1.1, WSDL |
| Messaging | Redis 7, StackExchange.Redis 2.13, `Microsoft.Extensions.Hosting` `BackgroundService` |
| Data | Entity Framework Core 8, Npgsql 8, PostgreSQL 16 |
| Validation | libphonenumber-csharp 9 |
| Frontend | HTML5, CSS3, vanilla JavaScript, `fetch` + `DOMParser` |
| Testing | xUnit, Moq, EF Core InMemory, `Microsoft.AspNetCore.Mvc.Testing` |
| Infrastructure | Docker, Docker Compose, GitHub Actions, GitHub Pages, Render, Neon.tech, Upstash |

## 📁 Project structure

```text
├── src/
│   ├── Hospital.Api/          SOAP contract (IHospitalService), DTOs, HospitalService, validation, typed faults
│   ├── Hospital.Messaging/    AppointmentEvent, RedisAppointmentPublisher, RedisNotificationWorker
│   └── Hospital.Data/         Entities, HospitalDbContext (keys, FKs, indexes, checks), seeding
├── tests/Hospital.Tests/      82 xUnit tests: data, messaging, API rules, SOAP-over-HTTP integration
├── frontend/                  index.html, styles.css, app.js, countries.js (static SOAP client)
├── scripts/                   smoke test, concurrency test, demo launcher, dev server, SQL helpers
├── assets/                    architecture and ER diagrams
├── soap-requests.http         ready-to-run SOAP requests (VS Code REST Client / SoapUI)
├── docker-compose.yml         PostgreSQL 16 + Redis 7 (+ optional API container)
├── Dockerfile                 production image, binds to $PORT
└── render.yaml                Render blueprint for the backend
```

## 🚀 Getting started

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`global.json` pins 8.0.4xx)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/)
- Python 3 (only for the helper scripts)

### Run locally

```bash
# 1. Infrastructure: PostgreSQL on localhost:5433, Redis on localhost:6380
docker compose up -d

# 2. Backend on http://localhost:5000  (or press F5 in VS Code)
dotnet run --project src/Hospital.Api

# 3. Frontend on http://localhost:5500
python scripts/serve_frontend.py

# 4. Verify every layer end to end (21 checks)
python scripts/smoke_test.py http://localhost:5000
```

On Windows, `powershell -ExecutionPolicy Bypass -File scripts\demo-start.ps1` starts everything at once and opens
the API log, a Redis `PSUBSCRIBE` listener, a `psql` console and the browser.

On first start the API creates the schema (`Database.EnsureCreated()`) and seeds **7 doctors** with eight 30-minute
slots on each of the next **20 business days**. Without any connection string it falls back to the EF Core InMemory
provider.

### Configuration

| Variable | Purpose | Example |
|---|---|---|
| `DATABASE_URL` | PostgreSQL URL or Npgsql string (wins over `ConnectionStrings:HospitalDb`) | `postgresql://user:pw@ep-x.eu-central-1.aws.neon.tech/neondb?sslmode=require` |
| `REDIS_URL` | Redis URL or StackExchange.Redis string (wins over `ConnectionStrings:Redis`) | `rediss://default:pw@eu1-x.upstash.io:6379` |
| `PORT` | Port to bind, set by the hosting platform | `10000` |

## 📡 SOAP API

| | |
|---|---|
| Endpoint | `POST /HospitalService.svc` |
| WSDL | `GET /HospitalService.svc?wsdl` · single file: `?singleWsdl` |
| Namespace | `http://seng315.group1/hospital` |
| SOAPAction | `"http://seng315.group1/hospital/IHospitalService/<Operation>"` |

| Operation | Input → output | Possible faults (`ErrorCode`) |
|---|---|---|
| `RegisterPatient` | `patient` → `PatientDto` | `VALIDATION_ERROR`, `DUPLICATE_NATIONAL_ID` |
| `GetPatientByNationalId` | `nationalId` → `PatientDto` | `VALIDATION_ERROR`, `PATIENT_NOT_FOUND` |
| `GetAllDoctors` | – → `DoctorDto[]` | – |
| `GetAvailableSlots` | `doctorId` → `DoctorAvailabilityDto[]` | `VALIDATION_ERROR`, `DOCTOR_NOT_FOUND` |
| `BookAppointment` | `request` → `AppointmentDto` | `PATIENT_NOT_FOUND`, `DOCTOR_NOT_FOUND`, `SLOT_NOT_FOUND`, `SLOT_DOCTOR_MISMATCH`, `SLOT_IN_PAST`, `SLOT_ALREADY_BOOKED`, `PATIENT_TIME_CONFLICT` |
| `CancelAppointment` | `appointmentId` → `AppointmentDto` | `APPOINTMENT_NOT_FOUND`, `APPOINTMENT_ALREADY_CANCELLED` |
| `GetPatientAppointments` | `nationalId` → `AppointmentDto[]` | `VALIDATION_ERROR`, `PATIENT_NOT_FOUND` |
| `GetRecentNotifications` | `count` (1–100) → `NotificationDto[]` | – |

<details>
<summary><b>Example: book an appointment</b></summary>

```http
POST /HospitalService.svc
Content-Type: text/xml; charset=utf-8
SOAPAction: "http://seng315.group1/hospital/IHospitalService/BookAppointment"

<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/">
  <soap:Body>
    <BookAppointment xmlns="http://seng315.group1/hospital">
      <request>
        <PatientId>1</PatientId>
        <DoctorId>1</DoctorId>
        <AvailabilityId>2</AvailabilityId>
        <Notes>Follow-up visit</Notes>
      </request>
    </BookAppointment>
  </soap:Body>
</soap:Envelope>
```

Booking the same slot again returns HTTP 500 with a SOAP fault:

```xml
<s:Fault>
  <faultcode xmlns:a="http://seng315.group1/hospital">a:SLOT_ALREADY_BOOKED</faultcode>
  <faultstring xml:lang="en-US">The slot on 2026-12-07 at 09:30 with Prof. Dr. Deniz Cantürk is already booked. Please choose another time.</faultstring>
  <detail>
    <HospitalFault xmlns="http://seng315.group1/hospital">
      <ErrorCode>SLOT_ALREADY_BOOKED</ErrorCode>
      <Message>…</Message>
      <Operation>BookAppointment</Operation>
      <Timestamp>…</Timestamp>
    </HospitalFault>
  </detail>
</s:Fault>
```

Elements inside `<patient>` and `<request>` must keep the order shown (WCF `DataContract` ordering).
</details>

**Using SoapUI:** *File → New SOAP Project*, initial WSDL `http://localhost:5000/HospitalService.svc?singleWsdl`.
[`soap-requests.http`](soap-requests.http) contains the same requests — valid and invalid — for the VS Code REST Client.

## 📨 Messaging

| Channel | Published by | Payload |
|---|---|---|
| `appointments:confirmed` | `BookAppointment`, after commit | `AppointmentEvent` (JSON) |
| `appointments:cancelled` | `CancelAppointment`, after commit | `AppointmentEvent` (JSON) |

```json
{
  "EventId": "f9a8cf78-0956-43ba-855a-8ac8dd36b824",
  "EventType": "AppointmentConfirmed",
  "AppointmentId": 12,
  "PatientName": "Deniz Şahin",
  "DoctorName": "Prof. Dr. Deniz Cantürk",
  "Department": "Cardiology",
  "AppointmentTime": "2026-12-07T09:30:00",
  "Timestamp": "2026-12-01T09:42:12.48Z"
}
```

Watch the events live:

```bash
docker exec -it hospital-redis redis-cli PSUBSCRIBE "appointments:*"
```

## 🗄 Data model

<p align="center">
  <img src="assets/er-diagram.svg" alt="Entity relationship diagram" width="900">
</p>

| Rule | Enforced by |
|---|---|
| National ID is unique and exactly 11 digits | Unique index + check constraint on `Patients.NationalId` |
| At most one confirmed appointment per slot | Filtered unique index `IX_Appointments_AvailabilityId_Confirmed` (`WHERE "Status" = 'Confirmed'`) |
| A doctor has no overlapping slots | Unique index on `(DoctorId, AvailableDate, StartTime)` + `EndTime > StartTime` check |
| Appointments cannot be orphaned | `ON DELETE RESTRICT` foreign keys to patient, doctor and slot |

## 🧪 Testing

```bash
dotnet test                                                    # 82 xUnit tests, no Docker needed
python scripts/smoke_test.py http://localhost:5000             # 21 end-to-end checks across all layers
python scripts/concurrency_test.py http://localhost:5000 10    # 10 parallel bookings of one slot → exactly 1 wins
```

| Suite | Covers |
|---|---|
| Data | Persistence, navigations, unique and filtered indexes, delete rules, seeding, `DATABASE_URL` parsing |
| Messaging | Event JSON contract, channel routing, publisher with a mocked `IConnectionMultiplexer`, failure tolerance, subscriber persistence, Redis URL parsing |
| API | Registration validation (National ID, international phone numbers, e-mail), booking rules, double booking, cancellation, notifications, generic internal fault |
| Integration | The real CoreWCF pipeline over HTTP: WSDL, SOAP envelopes, typed faults without stack traces, end-to-end booking, CORS, HTTPS WSDL behind a proxy |

## ☁️ Deployment

| Component | Platform | Notes |
|---|---|---|
| Frontend | **GitHub Pages** | Published from `frontend/` by [`.github/workflows/pages.yml`](.github/workflows/pages.yml) on every push to `main` |
| SOAP backend | **Render** (Docker) | [`Dockerfile`](Dockerfile) / [`render.yaml`](render.yaml); health check `/health`; binds to `$PORT` |
| PostgreSQL | **Neon.tech** | `DATABASE_URL` (TLS); schema created on first start |
| Redis | **Upstash** | `REDIS_URL` (`rediss://`, TLS) |

**Live endpoints**

| | URL |
|---|---|
| Web UI | https://sarpersakmak.github.io/SENG315-Hospital-Appointment-System/ |
| SOAP endpoint | `https://hospital-appointment-soap.onrender.com/HospitalService.svc` |
| WSDL (SoapUI) | https://hospital-appointment-soap.onrender.com/HospitalService.svc?singleWsdl |
| Health / status | https://hospital-appointment-soap.onrender.com/health · [/status](https://hospital-appointment-soap.onrender.com/status) |

The UI picks its backend automatically: the local API when opened from `localhost`, the Render API when opened from
GitHub Pages (override with `?api=<url>` or the ⚙ panel). Behind Render's TLS proxy the WSDL advertises `https://`
addresses. The free Render instance sleeps after 15 minutes without traffic; the first request then takes ~30–60 s.

## 👥 Team

| Member | GitHub | Layer |
|---|---|---|
| Sarper Sakmak | [@sarpersakmak](https://github.com/sarpersakmak) | API layer (SOAP / CoreWCF) & frontend |
| Meriç Kılıç | [@1namorata](https://github.com/1namorata) | Messaging layer (Redis Pub/Sub) |
| Zeynep Tuna Tosun | [@zeyneptunatosun](https://github.com/zeyneptunatosun) | Data layer (EF Core & PostgreSQL) |

## 📚 References

- [ASP.NET Core](https://learn.microsoft.com/aspnet/core) · [CoreWCF](https://github.com/CoreWCF/CoreWCF)
- [Entity Framework Core](https://learn.microsoft.com/ef/core/) · [Npgsql EF Core provider](https://www.npgsql.org/efcore/)
- [StackExchange.Redis](https://stackexchange.github.io/StackExchange.Redis/) · [Redis Pub/Sub](https://redis.io/docs/latest/develop/interact/pubsub/)
- [SOAP 1.1](https://www.w3.org/TR/2000/NOTE-SOAP-20000508/) · [SoapUI](https://www.soapui.org/docs/)
- [libphonenumber](https://github.com/google/libphonenumber)
- [Render](https://render.com/docs/docker) · [Neon](https://neon.tech/docs) · [Upstash](https://upstash.com/docs/redis) · [GitHub Pages](https://docs.github.com/pages)
