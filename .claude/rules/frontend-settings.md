---
paths:
  - "frontend/src/app/features/settings/**"
---

## Settings

- `/settings` is `SettingsPage` (`features/settings`, docs/UI_UX_SPEC.md §7.9), for `settings.manage` (`withPermission`, and "Setări generale" with `settings` last in the sidebar's Administrare): the h1 "Setări generale" and the card "Program de lucru" from `GET /api/settings/work-schedule` (`SettingsApi`): the work days as seven `kb-filter-chip`s, L to D, the short name `aria-hidden` and the full one as visually hidden text (no `aria-label`, so the name read holds what is seen; group 23), and the full one in the tooltip, "De la" and "Până la" as `<input type="time">`, the time zone to read, and "Salvează", on only once something changed. "Alege cel puțin o zi." and "Ora de început trebuie să fie înaintea celei de sfârșit." stop a save; a save says "Programul de lucru a fost salvat."; a 409 `Settings.ChangedMeanwhile`, which `BY_CODE` says, reads the schedule again. The page comes in a chunk of its own. The roles screen groups `settings.manage` under "Setări".
