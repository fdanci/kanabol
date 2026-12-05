---
paths:
  - "backend/**/Authentication/**"
  - "backend/**/Auth/**"
  - "backend/src/Kanabol.Api/Controllers/AuthController.cs"
---

## Authentication

- `POST /api/auth/login`, `refresh`, `logout` and `change-password`, and `GET /api/auth/me`. Access tokens go in the body and refresh tokens only in the `refresh_token` cookie, which is `Secure`, so tests have to call over `https://localhost` and browsers accept it on `http://localhost`.
- Every controller needs a signed-in user unless it says `[AllowAnonymous]`.
- While `MustChangePassword` is on, the API answers 403 `Auth.PasswordChangeRequired` everywhere except the public endpoints and those marked `[AllowedBeforePasswordChange]`.
- `RefreshTokensCleanupWorker` (Infrastructure, like `OverdueTasksWorker`, registered after it) runs `DeleteOldRefreshTokensCommand` at start and then every `Auth:RefreshTokenCleanupInterval`, each run in a scope of its own; a run that fails is logged and the next one still comes. The command deletes, in one `DELETE`, the rows that expired or were revoked over 30 days ago, and logs how many: a token revoked lately stays, so using it again still ends its family as a theft. `ApiFactory` turns it off, since tests make old rows of their own.
- Logins are limited to 5 per minute per client address, which comes from `X-Forwarded-For` on connections from private networks. Tests that log in give each attempt its own address: `AuthApiTest.Login` does it by itself.
- The people the tests make share one hash of the common `Password`, made once per suite (`PasswordHash` in `AuthApiTest` and `AuthHandlerTest`, from `new PasswordHasher()`): PBKDF2 for every person of every test had taken the merge into main to 188 s of its 180. A helper that makes people uses it, never `IPasswordHasher.Hash`; a test that swaps the hasher still sees its own in the handlers.
