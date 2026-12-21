# MediApp API

Backend for MediApp, a medication reminder and dose tracker. It's meant for people who take several medications and keep asking themselves "did I already take that one?", and later for the family members who help them. The Android and iOS apps live in their own repositories.

Built with .NET 10, ASP.NET Core, EF Core and PostgreSQL 18.

## What it does

- Accounts with short-lived JWT access tokens and refresh tokens that are replaced on every use
- Medications and their schedules: daily, on certain weekdays, every N days, every N hours, or only when needed
- Dose events: taken, skipped, corrected or undone. Nothing gets overwritten, so the history shows who marked what and when, and two people can't mark the same dose at the same time
- A calendar of planned doses with their state, next to the doses taken outside the plan
- For medications taken when needed, like painkillers: the last dose, how many were taken in the last 24 hours and when the next one fits the limits the user entered
- Appointments, single or as a series like weekly allergy shots. Each one in a series can be moved or deleted on its own
- Sync for the apps: every change to a profile gets the next number, phones send their own changes and pull everything after the last number they saw. When two phones edit the same row, the later edit stays, and a deletion always wins

The server doesn't send reminders. The phone sets them itself so they keep working without a connection; the server is there for backup, syncing between devices and, later on, sharing with family.

## Running it locally

You need the .NET 10 SDK and Docker.

```sh
./scripts/dev-setup.sh      # once: writes random local secrets to .env
docker compose up -d db
dotnet tool restore         # once: installs dotnet-ef
dotnet ef database update --project src/MediApp.Api
dotnet run --project src/MediApp.Api
```

The API listens on `http://localhost:5080`. In Development the API reference is at `/scalar` and the OpenAPI document at `/openapi/v1.json`. `postman/` has a collection that goes through every endpoint; run it with the Collection Runner.

No secrets are committed. `dev-setup.sh` generates the database password, the connection string and the JWT signing key into `.env`, which git ignores. The API reads `.env` only in Development; in production the same names (`ConnectionStrings__Default`, `Jwt__SigningKey`) come from environment variables.

## Tests

```sh
dotnet test
```

The API tests run against a real PostgreSQL that Testcontainers starts in Docker, so Docker has to be running.

## Why there is a fixtures folder

The code that turns a schedule into dose times ("every 8 hours from 08:00", "Monday, Wednesday and Friday at 09:00") exists three times: here in C#, and again in Kotlin and Swift in the apps. That's on purpose. The phone has to set reminders without a network connection, and the server has to come up with the same times for the calendar. If the two ever disagree, the phone rings at 08:00 while the calendar says 09:00.

`fixtures/` keeps the three in line. Each JSON file is one small case: a schedule, a date range and the dose times it should produce. Every implementation runs every file in its tests, so a new case only has to be written once. The awkward ones are there on purpose: daylight saving changes, a late dose pushing the following ones back, a dose taken exactly 24 hours ago dropping out of the daily count.

The expected values aren't copied from any of the implementations. Two small Python scripts in `fixtures/oracle/` work them out on their own and in a different way (the one for as-needed medications simply tries every minute), so a bug in one engine can't end up in the answer key. The apps keep a copy of this folder; this repository has the original. `fixtures/README.md` describes the format and the rules.

## Layout

| Path | What's in it |
| --- | --- |
| `src/MediApp.Api/` | The Web API, organized by feature (`Features/Auth`, `Features/Medications`, ...) |
| `src/MediApp.Scheduling/` | The schedule engine; its only dependency is NodaTime |
| `tests/` | Engine tests and API tests |
| `fixtures/` | Shared test cases for the schedule engines |
| `postman/` | Postman collection |
| `scripts/` | Local setup |
