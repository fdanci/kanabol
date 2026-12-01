-- Gives the trial tasks a past, so the reports and the chat's figures have something to show (docs/SPEC.md
-- section 21.9). The trial data is made through the API (scripts/demo-data.sh, scripts/search-data.sh), where no
-- time goes by: every task is created and finished at the moment the script runs, so the durations are all a few
-- seconds and no task has any worked time. This writes a past straight into the tables, which the API can't do.
--
-- For a trial database on a machine of one's own, never one with a team's real work: it rewrites tasks of the
-- projects FAC, MAG, RU, INF and SUP, which scripts/search-data.sh makes, and of no other.
--
-- Usage, after scripts/search-data.sh, with the API stopped or running:
--   psql "<connection>" -v ON_ERROR_STOP=1 -f scripts/report-data.sql
--   docker exec -i <database container> psql -U <user> -d <database> -v ON_ERROR_STOP=1 < scripts/report-data.sql
--
-- What it does, to the tasks numbered 1 to 12 of each of the five projects that aren't archived:
--   - finishes them: in Gata, at 14:00 UTC of a day between 3 and 36 days ago, three days apart by number, so a
--     question about the last 30 days leaves the oldest out;
--   - created 3 to 11 days before that, in În lucru 1 to 4 days before it, with the two moves in the history, as
--     the durations report reads them;
--   - an estimate of 1, 2, 4 or 8 hours, and half, nine tenths, one and a quarter or twice of it worked, so some
--     are over their estimate;
--   - a deadline for two in three: the day after they were finished, on time, or the day before, late.
-- And to the tasks numbered 13 to 15, which stay open: a deadline 1 to 3 days ago, so they are overdue now.
--
-- The titles and the descriptions stay as they are, so no task is vectorized again. Running it again writes the
-- same past from the new day: nothing is made twice.

BEGIN;

CREATE TEMP TABLE report_trial ON COMMIT DROP AS
SELECT task.id,
       task.project_id,
       task.created_by_id,
       task.number,
       date_trunc('day', now()) - make_interval(days => task.number * 3) + interval '14 hours' AS done_at,
       (ARRAY[60, 120, 240, 480])[1 + task.number % 4] AS estimate,
       (ARRAY[0.5, 0.9, 1.25, 2.0])[1 + (task.number + ascii(project.key)) % 4] AS worked_share
FROM task_items task
JOIN projects project ON project.id = task.project_id
WHERE project.key IN ('FAC', 'MAG', 'RU', 'INF', 'SUP')
  AND task.number BETWEEN 1 AND 12
  AND task.archived_at IS NULL;

UPDATE task_items task
SET column_id = done.id,
    position = trial.number,
    created_at = trial.done_at - make_interval(days => 3 + trial.number % 9),
    completed_at = trial.done_at,
    estimated_minutes = trial.estimate,
    worked_seconds = round(trial.estimate * 60 * trial.worked_share)::int,
    work_started_at = NULL,
    pause_reason = NULL,
    due_date = CASE trial.number % 3
        WHEN 0 THEN trial.done_at + interval '1 day'
        WHEN 1 THEN trial.done_at - interval '1 day'
    END
FROM report_trial trial
JOIN board_columns done ON done.project_id = trial.project_id AND done.kind = 'Done'
WHERE task.id = trial.id;

DELETE FROM task_history_entries entry
USING report_trial trial
WHERE entry.task_id = trial.id
  AND entry.field = 'ColumnId';

INSERT INTO task_history_entries (id, task_id, field, old_value, new_value, changed_by_id, changed_at)
SELECT gen_random_uuid(), trial.id, 'ColumnId', backlog.id::text, doing.id::text, trial.created_by_id,
       trial.done_at - make_interval(days => 1 + trial.number % 4)
FROM report_trial trial
JOIN board_columns backlog ON backlog.project_id = trial.project_id AND backlog.kind = 'Backlog'
JOIN board_columns doing ON doing.project_id = trial.project_id AND doing.kind = 'InProgress'
UNION ALL
SELECT gen_random_uuid(), trial.id, 'ColumnId', doing.id::text, done.id::text, trial.created_by_id, trial.done_at
FROM report_trial trial
JOIN board_columns doing ON doing.project_id = trial.project_id AND doing.kind = 'InProgress'
JOIN board_columns done ON done.project_id = trial.project_id AND done.kind = 'Done';

UPDATE task_items task
SET due_date = date_trunc('day', now()) - make_interval(days => task.number - 12) + interval '9 hours'
FROM projects project
WHERE project.id = task.project_id
  AND project.key IN ('FAC', 'MAG', 'RU', 'INF', 'SUP')
  AND task.number BETWEEN 13 AND 15
  AND task.archived_at IS NULL
  AND task.completed_at IS NULL;

SELECT count(*) AS finished_by_this_script FROM report_trial;

COMMIT;
