---
paths:
  - "backend/**/Users/**"
  - "backend/**/Roles/**"
  - "backend/src/Kanabol.Api/Controllers/UsersController.cs"
  - "backend/src/Kanabol.Api/Controllers/RolesController.cs"
  - "backend/src/Kanabol.Api/Controllers/PermissionsController.cs"
---

## Users and roles

| Endpoint                                                                                                    | Does                                                                                                                                                                | Needs          |
| ----------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------- |
| `GET /api/roles`, `GET /api/roles/{id}`, `POST /api/roles`, `PUT /api/roles/{id}`, `DELETE /api/roles/{id}` | Roles and their permissions                                                                                                                                         | `roles.manage` |
| `GET /api/permissions`                                                                                      | Every permission that exists                                                                                                                                        | `roles.manage` |
| `GET /api/users`, `GET /api/users/{id}`, `POST /api/users`, `PUT /api/users/{id}`                           | Users, with an initial password on creation                                                                                                                         | `users.manage` |
| `GET /api/users/assignable-roles`                                                                           | The roles this caller can give                                                                                                                                      | `users.manage` |
| `PUT /api/users/{id}/role`, `POST /api/users/{id}/deactivate`                                               | Another role, or deactivation. Both end the user's sessions                                                                                                         | `users.manage` |
| `POST /api/users/{id}/activate`                                                                             | Brings a deactivated user back, with their role and password, and no session                                                                                        | `users.manage` |
| `POST /api/users/{id}/reset-password`                                                                       | A new initial password from `initialPassword`, which the user has to change at their next login. Unlocks the account and ends the user's sessions. Not for your own | `users.manage` |

- These handlers check twice: `[HasPermission]` reads the token, and `CurrentPermissions` reads the database. So someone deactivated, demoted or whose password was reset a moment ago can't use the token they still hold here. Any other endpoint with only `[HasPermission]` stays open to them until the token expires.
- Nobody gives more than they have, or reaches above themselves: a role can only be edited or deleted by someone who holds all its permissions, old and new, and a user can only get a role whose permissions the caller holds. Nobody changes a user who has permissions they don't.
- The Admin role can't be renamed, restricted or deleted, and the last active user with it can't be deactivated or moved. `LastAdminGuard` holds that when requests race: `roles.holders_version` changes when someone leaves the role, and `users.role_id` and `users.is_active` are concurrency tokens, so a save based on an old read gets a 409 `User.ChangedMeanwhile` and changes nothing.
- Names and emails refuse control and invisible characters. Role names are unique whatever their case, which `ux_roles_lower_name` holds in the database.
- What MVC refuses before a handler runs, such as a missing field or a value of the wrong type, answers 400 with code `Validation` and the field in camelCase, like the validators. Tests stop a request at a chosen read of the clock with `ManagementHandlerTest.PausedAtClockCall`, to put another request exactly before its save.
- Swagger, on http://localhost:5200/swagger in Development only, takes the `accessToken` from `POST /api/auth/login` in its Authorize button.
