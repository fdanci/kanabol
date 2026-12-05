---
paths:
  - "backend/**/Settings/**"
  - "backend/src/Kanabol.Api/Controllers/SettingsController.cs"
---

## General settings

| Endpoint                          | Does                                                                                                                                                                                                                                             | Needs             |
| --------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ----------------- |
| `GET /api/settings/work-schedule` | The work schedule, `{ days, start, end, timeZone }`: the work days as ISO numbers (1 is Monday), the hours as `HH:mm`                                                                                                                            | signed in         |
| `PUT /api/settings/work-schedule` | Another `days` (1 to 7, at least one, none twice), `start` and `end` (`HH:mm`, `start` before `end`), with 400 on the wrong one                                                                                                                  | `settings.manage` |
| `GET /api/settings/chat-model`    | The chat's models, `{ enabled, models, defaultModel }`: each model with `id`, `name` and its list prices `inputUsdPerMillionTokens` and `outputUsdPerMillionTokens`, in `Chat:Models`' order, and the default's id; off, no model and no default | `settings.manage` |
| `PUT /api/settings/chat-model`    | Another `defaultModel`, an id of `Chat:Models`, 400 on it otherwise, 409 `Chat.TurnedOff` with the chat off; answers as the GET                                                                                                                  | `settings.manage` |

- One row, `work_schedules`, which the migration `AddWorkSchedule` made, Monday to Friday, 08:30–16:30. The second of two changes at once gets 409 `Settings.ChangedMeanwhile` (`xmin`), and `SetWorkScheduleCommandHandler` checks `settings.manage` again in the database, as the user and role handlers do, and logs each change at `Information` with who made it and the schedule before and after.
- The zone isn't in the database: it's `Schedule:TimeZone` (`ScheduleOptions`), validated at start. A change of schedule counts from now on: an interval still open in În lucru is counted with the schedule of the moment it's read or closed.
- The default chat model (`docs/SPEC.md` §25.2, group 33): one row, `chat_settings` (`ChatSettings`), which the migration `AddChatModels` made with no model, so the first of `Chat:Models` is the default; also while the one chosen isn't in the list, the row staying as it is. `SetDefaultChatModelCommandHandler` checks `settings.manage` again in the database, then the chat off, then the list, and logs `Default chat model changed by {UserId} from {OldModel} to {NewModel}`; the second of two changes at once gets 409 `Settings.ChangedMeanwhile` (`xmin`), whose message is now the settings', not the schedule's. Only new conversations take it.
