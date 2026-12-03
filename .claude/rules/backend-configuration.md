---
paths:
  - "backend/src/Kanabol.Api/appsettings*.json"
  - "backend/src/Kanabol.Infrastructure/Configuration/**"
  - "backend/**/*Options.cs"
  - "compose*.yaml"
  - ".env.example"
---

## Environment variables

In Docker and production, settings come from environment variables:

| Variable                               | Value                                                                                                                                                        |
| -------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `ASPNETCORE_ENVIRONMENT`               | `Production` unless set                                                                                                                                      |
| `ConnectionStrings__Default`           | The PostgreSQL connection string                                                                                                                             |
| `Jwt__Secret`                          | The key that signs JWTs                                                                                                                                      |
| `Admin__InitialPassword`               | The first admin's password, needed on the first start only                                                                                                   |
| `Storage__Root`                        | The attachments folder, `/data/attachments` by default                                                                                                       |
| `Storage__AllowedExtensions`           | The extensions a file may have, one value separated by commas, `pdf,png`, which replaces the whole default list in `appsettings.json`                        |
| `Database__MigrateOnStartup`           | `true` by default                                                                                                                                            |
| `Alerts__OverdueCheckInterval`         | How often the API looks for overdue tasks, `00:15:00` by default, at least `00:01:00` and at most a day                                                      |
| `Alerts__OverdueCheckEnabled`          | `true` by default; `false` stops the overdue check, as the API's tests do                                                                                    |
| `Auth__RefreshTokenCleanupInterval`    | How often the API deletes the refresh tokens that expired or were revoked over 30 days ago, `1.00:00:00` by default, at least `01:00:00` and at most 30 days |
| `Auth__RefreshTokenCleanupEnabled`     | `true` by default; `false` stops the cleanup, as the API's tests do                                                                                          |
| `Schedule__TimeZone`                   | The time zone of the work schedule's hours, `Europe/Bucharest` by default; the API image carries the zone data                                               |
| `Serilog__WriteTo__1__Args__serverUrl` | Seq's address, `http://seq:5341` by default                                                                                                                  |
| `Embeddings__Enabled`                  | `false` by default; `true` turns the vectorization on, from `EMBEDDINGS_ENABLED` in `.env`                                                                   |
| `Embeddings__Model`                    | The model the deployment runs, such as `text-embedding-3-small`, from `EMBEDDINGS_MODEL`; no default                                                         |
| `Embeddings__UsdPerMillionTokens`      | What a million tokens cost, in dollars, such as `0.025` for `text-embedding-3-small`, from `EMBEDDINGS_USD_PER_MILLION_TOKENS`; above 0, no default          |
| `Embeddings__Interval`                 | How often the vectorization runs, `00:05:00` by default, at least `00:01:00` and at most a day                                                               |
| `Embeddings__BatchSize`                | The texts sent to the model in one call, `64` by default, 1 to 2048                                                                                          |
| `Embeddings__Azure__Endpoint`          | The Azure resource's https address, from `EMBEDDINGS_AZURE_ENDPOINT`                                                                                         |
| `Embeddings__Azure__Deployment`        | The deployment's name, from `EMBEDDINGS_AZURE_DEPLOYMENT`                                                                                                    |
| `Embeddings__Azure__ApiKey`            | The deployment's key, from `EMBEDDINGS_AZURE_API_KEY`; never in git                                                                                          |
| `Chat__Enabled`                        | `false` by default; `true` turns the chat on, from `CHAT_ENABLED` in `.env`, and then needs `Embeddings__Enabled=true`                                       |
| `Chat__Model`                          | The id of the chat model, such as `claude-opus-5-5`, from `CHAT_MODEL`; no default                                                                           |
| `Chat__InputUsdPerMillionTokens`       | What a million tokens the model reads outside the prompt cache cost, in dollars, such as `4`, from `CHAT_INPUT_USD_PER_MILLION_TOKENS`; above 0, no default  |
| `Chat__OutputUsdPerMillionTokens`      | What a million tokens the model writes cost, in dollars, such as `20`, from `CHAT_OUTPUT_USD_PER_MILLION_TOKENS`; above 0, no default                        |
| `Chat__CacheWriteUsdPerMillionTokens`  | What a million tokens written into the prompt cache cost, in dollars, such as `5`, from `CHAT_CACHE_WRITE_USD_PER_MILLION_TOKENS`; above 0, no default       |
| `Chat__CacheReadUsdPerMillionTokens`   | What a million tokens read from the prompt cache cost, in dollars, such as `0.2`, from `CHAT_CACHE_READ_USD_PER_MILLION_TOKENS`; above 0, no default         |
| `Chat__MonthlyLimitUsd`                | The most the calls to the models may cost in a calendar month, in dollars, such as `10`, from `CHAT_MONTHLY_LIMIT_USD`; above 0, no default                  |
| `Chat__MaxToolRounds`                  | How many times the model may ask for tools in one question, `5` by default, 1 to 20                                                                          |
| `Chat__MaxAnswerTokens`                | The most tokens one answer of the model may have, its thinking included, `4096` by default, 256 to 16000                                                     |
| `Chat__Timeout`                        | How long one call to the chat model may take, `00:01:00` by default, at least `00:00:05` and at most `00:05:00`                                              |
| `Chat__Anthropic__ApiKey`              | The key of the Claude API, from `CHAT_ANTHROPIC_API_KEY`; never in git                                                                                       |
| `Chat__Anthropic__Endpoint`            | The API's address, `https://api.anthropic.com/` by default; https, or http on this machine only, for a stand-in                                              |
