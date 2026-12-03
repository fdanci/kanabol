---
paths:
  - "backend/**/Settings/**"
  - "backend/src/Kanabol.Api/Controllers/SettingsController.cs"
---

## General settings

| Endpoint                          | Does                                                                                                                            | Needs             |
| --------------------------------- | ------------------------------------------------------------------------------------------------------------------------------- | ----------------- |
| `GET /api/settings/work-schedule` | The work schedule, `{ days, start, end, timeZone }`: the work days as ISO numbers (1 is Monday), the hours as `HH:mm`           | signed in         |
| `PUT /api/settings/work-schedule` | Another `days` (1 to 7, at least one, none twice), `start` and `end` (`HH:mm`, `start` before `end`), with 400 on the wrong one | `settings.manage` |

- One row, `work_schedules`, which the migration `AddWorkSchedule` made, Monday to Friday, 08:30–16:30. The second of two changes at once gets 409 `Settings.ChangedMeanwhile` (`xmin`), and `SetWorkScheduleCommandHandler` checks `settings.manage` again in the database, as the user and role handlers do, and logs each change at `Information` with who made it and the schedule before and after.
- The zone isn't in the database: it's `Schedule:TimeZone` (`ScheduleOptions`), validated at start. A change of schedule counts from now on: an interval still open in În lucru is counted with the schedule of the moment it's read or closed.
