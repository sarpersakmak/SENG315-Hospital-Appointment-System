-- Resets the demo data so a presentation starts from a clean state (IDs start again at 1).
-- Keeps the seeded doctors and their slots; removes patients, appointments and notification logs.
--
-- Local (Docker):  Get-Content scripts/reset-demo-data.sql | docker exec -i hospital-postgres psql -U hospital -d hospitaldb
-- Neon.tech:       paste into the SQL Editor of your Neon project and run.

TRUNCATE "NotificationLogs", "Appointments", "Patients" RESTART IDENTITY CASCADE;
UPDATE "DoctorAvailabilities" SET "IsBooked" = false WHERE "IsBooked";

SELECT (SELECT COUNT(*) FROM "Doctors") AS doctors,
       (SELECT COUNT(*) FROM "DoctorAvailabilities") AS slots,
       (SELECT COUNT(*) FROM "Patients") AS patients,
       (SELECT COUNT(*) FROM "Appointments") AS appointments;
