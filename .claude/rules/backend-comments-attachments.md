---
paths:
  - "backend/**/Comments/**"
  - "backend/**/Attachments/**"
  - "backend/**/Storage/**"
  - "backend/src/Kanabol.Api/Controllers/CommentsController.cs"
  - "backend/src/Kanabol.Api/Controllers/AttachmentsController.cs"
---

## Comments

| Endpoint                                           | Does                                                                      | Needs                                                        |
| -------------------------------------------------- | ------------------------------------------------------------------------- | ------------------------------------------------------------ |
| `GET /api/tasks/{id}/comments`                     | Every comment of the task, from the oldest, without pages, with `canEdit` | member, `projects.view_all` or `manage`                      |
| `POST /api/tasks/{id}/comments`                    | A comment with `body`, answered with where it is, `/api/comments/{id}`    | a real membership, an open project and an open task          |
| `GET /api/comments/{id}`, `PUT /api/comments/{id}` | One comment, and another `body` for it                                    | reading as for the list; changing, its author, as for adding |

- A body is basic markdown, like a description, of 1 to 5,000 characters, lines and tabs kept, other hidden characters refused (400 on `body`), its blank end trimmed. Nothing deletes a comment in v1: `DELETE` answers 405.
- Someone else's comment answers 403 `Comment.NotYours`, even for the project's owner; a missing one 404 `Comment.NotFound`. An archived task answers 409 `Task.Archived` to a new comment or an edit, and its comments are there only for `tasks.archive`, from the token, as the task is: anyone else gets 404 `Task.NotFound` (`TaskVisibility`).
- A comment comes through `TaskItem.AddComment`, which raises `CommentAddedEvent`. It isn't a change of the task: no history, no `updated_at`. `CommentAddedEventHandler` gives the task's assignees and its creator a `CommentAdded` notification, each once, not the author, "Ana commented on KAN-1: Login SSO", all in one save, and only to those who can still open the task: active members of the project. An edit notifies nobody.

## Attachments

| Endpoint                           | Does                                                                                                                | Needs                                                                   |
| ---------------------------------- | ------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------- |
| `POST /api/tasks/{id}/attachments` | One file, as multipart in the field `file`, answered with where it is, `/api/attachments/{id}`. The task lists them | a real membership, an open project and an open task                     |
| `GET /api/attachments/{id}`        | The file, always as a download (`Content-Disposition: attachment`, `nosniff`), under the name it came with          | member, `projects.view_all` or `manage`                                 |
| `DELETE /api/attachments/{id}`     | Deletes the row, then the file on disk                                                                              | whoever uploaded it, still a real member, or `tasks.archive`; open task |

- A file goes up to 25 MB, 25 × 1,048,576 bytes, with an extension of `Storage:AllowedExtensions`, the last one after a dot, in any case. That setting is one value separated by commas, `pdf,png,jpg,jpeg,gif,txt,md,csv,xlsx,docx,zip` in `appsettings.json`, so `Storage__AllowedExtensions=pdf,png` replaces the whole list; the API refuses to start without an extension, or with a list by index (`Storage__AllowedExtensions__0`), which binding to one value would drop without a word. Anything else answers 400 on `file`: a bigger file, another extension, a name empty, over 255 characters or with a hidden character, no file, two files or another field. The request may be 1 MB bigger than the file; above that MVC doesn't read the form (`DisableFormValueModelBinding`) and the action answers the same 400. nginx stops a request over 30 MB with 413.
- The name keeps only what comes after the last `/` or `\`, and never reaches the disk: `LocalFileStorage` keeps the file as `{yyyy}/{MM}/{guid}{ext}` under `Storage:Root`, the extension in lower case, and refuses a key leading outside the root. The content type comes from the extension. A relative root is taken from the folder the API runs in.
- The file goes to disk first, then its row; a save that fails deletes the file again. Deleting goes the other way, and a file the disk keeps after its row went is a warning in the log. The task lists its files in its DTO, from the first, with `canDelete`.
- An archived task answers 409 `Task.Archived` to an upload and a delete, and its files are there only for `tasks.archive`, as its comments: anyone else gets 404 `Attachment.NotFound`. Someone else's file answers 403 `Attachment.NotYours`.
- `TaskItem.AddAttachment` and `RemoveAttachment` raise `AttachmentsChangedEvent`, which the board hears as `TaskUpdated` with `Attachments`. Attachments aren't in the history.
