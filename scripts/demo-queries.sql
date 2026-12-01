-- Queries for the "Data layer" part of the live demo.
-- Local:  docker exec -it hospital-postgres psql -U hospital -d hospitaldb   then paste a query
-- Neon:   SQL Editor in the Neon console
-- (Table and column names are PascalCase, so they must be in double quotes.)

-- 1) Latest appointments
SELECT a."Id", p."FullName" AS patient, d."FullName" AS doctor, s."AvailableDate", s."StartTime", a."Status"
FROM "Appointments" a
JOIN "Patients" p ON p."Id" = a."PatientId"
JOIN "Doctors" d ON d."Id" = a."DoctorId"
JOIN "DoctorAvailabilities" s ON s."Id" = a."AvailabilityId"
ORDER BY a."Id" DESC LIMIT 5;

-- 2) Booked slots (IsBooked flips to true on booking and back to false on cancellation)
SELECT "Id", "DoctorId", "AvailableDate", "StartTime", "IsBooked"
FROM "DoctorAvailabilities" WHERE "IsBooked" ORDER BY "AvailableDate", "StartTime";

-- 3) Events delivered by Redis Pub/Sub and stored by the background subscriber
SELECT "Id", "Channel", "EventType", "ReceivedAt" FROM "NotificationLogs" ORDER BY "Id" DESC LIMIT 5;

-- 4) Database-level integrity rules (unique / filtered unique indexes)
SELECT indexname, indexdef FROM pg_indexes WHERE tablename IN ('Patients', 'Appointments') ORDER BY indexname;
