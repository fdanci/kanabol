---
paths:
  - "frontend/src/app/core/realtime/**"
---

## Real time

- `Realtime` (`core/realtime`) holds the one connection to `/hubs/board` (docs/SPEC.md §9), made by `HUB_LINK_FACTORY` with `@microsoft/signalr`, over WebSockets only, as the API offers, after a negotiation that gives the connection id. The bell opens it once the user is signed in (`open()`, no project: the API joins the user's own group by itself), a board joins its project on it, and it closes when the session ends. SignalR reconnects by itself, after 0, 2, 10 and 30 seconds, and when it gives up, or can't start, `Realtime` starts it again after 1, 5, then every 30 seconds; after either, it joins its projects again and calls the `onReconnected` handlers, who read what they missed. `JoinProject` answers null for a join and the code for a refusal, such as `Project.MemberRequired`, which goes to the log as a warning: the board says so itself when it reads.
- The token goes in the hub's address, so the connection asks `AuthStore.freshToken()` each time it connects: the token, or a refreshed one when it has 30 seconds or less left, counted from its own lifetime (`exp` less `iat`) since it came, as this computer's clock may be off the API's. The API closes a connection when its token expires, with leave to reconnect, which SignalR does with a fresh one.
- `on('TaskMoved', handler)` gives the payload typed by the event's name (`BoardEvents` in `core/realtime/models.ts`) and returns the function that stops listening. The board listens to its project's events and the bell to `NotificationCreated`; not the List, the panel or the notifications page.
- The connection's id lives in `TabConnection`, which `connectionInterceptor` reads, so the API's requests don't pull SignalR into the first bundle. The bell, which is in the first bundle, reaches `Realtime` only through `import('../realtime/realtime')`; the board's store imports it as usual, so SignalR comes in one chunk the two share.
- `HubLog` passes SignalR's log to `Logger`, with `access_token` hidden: warnings and errors as warnings, since a lost connection comes back by itself, critical ones as errors, the rest as debug.
- Specs stand in for the connection with a `HubLink`, and for the whole service with `FakeRealtime` (`realtime-testing.ts`), which any spec that shows the board or the bell provides, its `opened` counting the bell's `open()`: `provideFakeRealtime()`.
