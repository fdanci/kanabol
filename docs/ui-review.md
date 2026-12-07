# Verificarea UI (grupul 19b)

Fiecare ecran din `docs/UI_UX_SPEC.md` §7, în light și în dark, verificat cu `axe-core` și pentru `prefers-reduced-motion` (UI §8, §9, §15; `docs/SPEC.md` §13.5). Făcută pe 2026-11-09, pe `feature/delivery`, și reluată în grupul 20, pe `feature/collation`, după token-urile de contrast (mai jos).

## Cum

- **Datele**: `scripts/demo-data.sh` pe un API local în Production, pe o bază proprie, cu verificarea întârziatelor la un minut, ca notificările „a depășit deadline-ul” să existe. Aplicația din `ng serve`, cu proxy spre acel API. Adminul e cel care se uită, cu 13 notificări necitite.
- **axe-core** 4.14 (dependență de dev în `frontend/package.json`), rulat în Browser pane pe fiecare ecran, cu regulile `wcag2a`, `wcag2aa`, `wcag21a`, `wcag21aa`, `wcag22aa` și `best-practice`. Tema vine din `prefers-color-scheme`, pe care aplicația o urmează cât omul nu a ales una. Viewport 1440×900.
- **Capturile**: PNG de 1440×900 în `docs/screens/`, `<secțiune>-<ecran>-<temă>.png`, dintr-un Edge headless condus prin protocolul DevTools, pe aceleași date, după reparațiile de mai jos. Refăcute în grupul 20 cu token-urile noi, pe aceleași date.
- **Mișcarea**: în Browser pane (care raportează `reduce`), fiecare element cu o tranziție mai lungă de 0 și fiecare animație care rulează; apoi în Edge headless, cu API-ul încetinit, `reduce` față de `no-preference`.

## Ecranele

| UI §7 | Ecranul                                  | Capturile                                                                       |
| ----- | ---------------------------------------- | ------------------------------------------------------------------------------- |
| 7.1   | Login                                    | `7.1-login-light.png`, `7.1-login-dark.png`                                     |
| 7.1   | Schimbarea obligatorie a parolei (Ioana) | `7.1-parola-noua-*.png`                                                         |
| 7.2   | Panou principal                          | `7.2-panou-*.png`                                                               |
| 7.2   | Task-urile mele                          | `7.2-task-urile-mele-*.png`                                                     |
| 7.3   | Proiecte                                 | `7.3-proiecte-*.png`                                                            |
| 7.3   | Proiect: Listă, Membri, Rapoarte, Setări | `7.3-lista-*.png`, `7.3-membri-*.png`, `7.3-rapoarte-*.png`, `7.3-setari-*.png` |
| 7.4   | Board                                    | `7.4-board-*.png`                                                               |
| 7.5   | Panoul task-ului, peste board            | `7.5-task-*.png`                                                                |
| 7.6   | Meniul clopoțelului și pagina Notificări | `7.6-notificari-meniu-*.png`, `7.6-notificari-*.png`                            |
| 7.7   | Utilizatori și Roluri                    | `7.7-utilizatori-*.png`, `7.7-roluri-*.png`                                     |
| 7.8   | Rapoarte                                 | `7.8-rapoarte-*.png`                                                            |
| 7.8   | Rapoarte: „Estimare și timp lucrat” (22) | `7.8-rapoarte-estimare-*.png`                                                   |
| 7.9   | Setări generale (grupul 22)              | `7.9-setari-generale-*.png`                                                     |
| 7.10  | Chat, o conversație deschisă (grupul 29) | `7.10-chat-*.png`                                                               |
| 7.10  | Chat, răspunsul care curge (grupul 35)   | `7.10-chat-curge-*.png`                                                         |
| 7.11  | Costuri chat, pe luni (grupul 29)        | `7.11-costuri-chat-*.png`                                                       |

## Ce a găsit axe-core, înainte de reparații

Aceleași reguli în light și în dark:

| Regula                                 | Impact   | Unde                                                                                                         |
| -------------------------------------- | -------- | ------------------------------------------------------------------------------------------------------------ |
| `color-contrast`                       | serious  | toate ecranele cu shell: textul în `--kb-text-500` la 12–13px (detaliat mai jos)                             |
| `color-contrast`                       | serious  | 7.3 Membri, doar în dark: chip-ul „Owner”, `text-900` pe `--kb-sky-300` (#eef2ff pe #3d6fc9, 4,35:1)         |
| `region`                               | moderate | toate ecranele cu shell: logo-ul din navbar și „Versiunea 0.1.0” din sidebar, în afara oricărui landmark     |
| `heading-order`                        | moderate | 7.4 Board: coloanele erau `h3` sub `h1`-ul paginii                                                           |
| `label-content-name-mismatch`          | serious  | 7.4 Board: numele accesibil al cardului e „PORT-2 Pagina de facturi…”, fără prioritate, deadline și asignați |
| `aria-prohibited-attr` (de verificat)  | —        | 7.4 Board: numărul coloanei, un `span` cu `aria-label`; 7.3 Listă: iconița „Gata”, la fel                    |
| `aria-valid-attr-value` (de verificat) | —        | 7.1 Login și Schimbarea parolei: `aria-describedby` spre erori care nu sunt încă pe pagină                   |
| `region`                               | moderate | 7.5 și 7.6 meniul: overlay-ul Material (dialogul, meniul) e lângă `body`, în afara landmark-urilor           |

Mișcarea: cu `reduce`, câmpurile, `kb-filter-chip`, select-urile, rândurile tabelelor, link-urile din sidebar și iconițele păstrau tranziția de 120 ms (UI §8 cere 0 ms pentru toate). Shimmer-ul se oprea deja.

## Ce am reparat

| Problema                                   | Reparația                                                                                                                  | Verificată de                                                |
| ------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------ |
| Tranziții de 120 ms sub `reduce`           | `styles.scss`: sub `prefers-reduced-motion: reduce`, `transition-duration` și `transition-delay` 0 ms pe tot, `!important` | `check-release.sh` 3 în CSS-ul construit; Edge: 0,12 s → 0 s |
| Logo-ul în afara landmark-urilor           | `kb-navbar` are `role="banner"`                                                                                            | `layout.spec.ts`                                             |
| Versiunea în afara landmark-urilor         | „Versiunea 0.1.0” e un `footer`                                                                                            | `layout.spec.ts`                                             |
| Coloanele board-ului `h3` sub `h1`         | `h2`, cu același stil (`kb-subtitle`)                                                                                      | `board-page.spec.ts`                                         |
| `aria-label` pe numărul coloanei           | cifra e `aria-hidden`, iar „3 task-uri” e text ascuns lângă ea                                                             | `board-page.spec.ts`                                         |
| `aria-label` pe iconița „Gata” din listă   | `role="img"`, ca iconița din capul coloanei                                                                                | `task-list-page.spec.ts`                                     |
| `aria-describedby` spre erori care lipsesc | doar cât eroarea e pe pagină; parola nouă rămâne descrisă de reguli                                                        | `auth-pages.spec.ts`                                         |

Nicio reparație nu schimbă ce spun specurile. După ele, pe fiecare ecran, în ambele teme, au rămas doar cele de mai jos.

## Ce a rămas după 19b (în Blocked atunci), și cum s-a decis

1. **`--kb-text-500` la 12–13px.** UI §2.2 îl permitea doar pentru text de cel puțin 14px bold sau 18px, dar §6.0.7 (titlurile grupurilor din sidebar), §6.3 (textul de ajutor) și §7.4 (cheia de pe card) îl cer la mărimea `caption`, iar codul îl folosește la fel pentru meta: cheile task-urilor (card, Listă, Task-urile mele, panou), timpii relativi, cheile proiectelor, versiunea. Măsurat: în light 4,05:1 pe alb, 3,98 pe sidebar (#fcfdff), 3,81 pe zebra tabelelor (#f7f8fa), 3,65 pe rândurile necitite (#ecf4fc); în dark 3,99 pe #141c32, 3,86 pe #161f36, 3,59 pe #1c253c, 3,33 pe #1e2a4a. Decis în UI v1.20: `--kb-text-500` #697078 în light (4,51–5,01:1 pe aceleași fundaluri) și #8692ae în dark (4,54–5,77:1), tot sub `text-600`, deci ierarhia rămâne. Aplicat în grupul 20.
2. **Chip-ul „Owner” în dark**: `text-900` pe `--kb-sky-300` #3d6fc9, 4,35:1 la 12px. Decis în UI v1.20: `--kb-sky-300` în dark #3b6cc7 (4,52:1), `--kb-chart-2` rămâne #3d6fc9. Aplicat în grupul 20.
3. **Numele cardului de pe board** (`label-content-name-mismatch`, regulă experimentală în axe 4.14): numele e cheia și titlul, iar cardul arată și prioritatea, deadline-ul și inițialele asignaților. Regula pică și cu tot textul vizibil copiat în nume, deci nu poate trece din `aria-label`. Decis în UI v1.20 (§7.4): rămâne cheia și titlul, tastele în `aria-describedby`.
4. **Overlay-urile Material** (`region` la dialog și meniu): containerul overlay-ului CDK stă lângă `body`, cum le pune Material. Decis în UI v1.20 (§6.0.5, §6.0.6): acceptat, ca celelalte excepții Material.

## Grupul 20: token-urile de contrast

Pe 2026-11-09, pe `feature/collation`, cu `--kb-text-500` #697078 / #8692ae și `--kb-sky-300` #3b6cc7 în dark (UI §2.1–§2.3, §3.2) în `_tokens.scss`. Aceleași date ca în 19b (`scripts/demo-data.sh` pe un API local în Production, adminul cu 13 notificări necitite), aplicația din `ng serve`, axe-core 4.14 în Browser pane, la 1440×900, cu tema din `prefers-color-scheme`.

| Ecranul                        | Regulile                                  | Light                                                                                              | Dark                                                             |
| ------------------------------ | ----------------------------------------- | -------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------- |
| 7.2 Panou principal (cu shell) | toate, ca în 19b                          | 0 încălcări                                                                                        | 0 încălcări                                                      |
| 7.3 Membri (`7.3-membri`)      | toate, ca în 19b                          | 0 încălcări; „Owner” `#052063` pe #91c4fb                                                          | 0 încălcări; „Owner” `#eef2ff` pe #3b6cc7                        |
| Toate cele 13 ecrane cu shell  | `color-contrast`                          | 0 încălcări                                                                                        | 0 încălcări                                                      |
| Contraprobă: valorile vechi    | toate, valoarea pusă pe `:root` în pagină | Panou cu #787f86: 15 noduri `color-contrast` (titlurile grupurilor din sidebar, versiunea, cheile) | Membri cu #3d6fc9: cele 2 chip-uri „Owner”; cu #6f7b96: 3 noduri |

Cele 13 ecrane cu shell: Panou, Task-urile mele, Proiecte, proiectul cu Listă, Membri, Rapoarte, Setări și Board, Notificări, Utilizatori, Roluri, Rapoarte și panoul task-ului. Rămân „de verificat”, ca în 19b, doar butoanele pline cu gradient (`kb-default`), verificate de mână mai jos.

Capturile din `docs/screens/` sunt refăcute cu token-urile noi, pe aceleași date, cu același Edge headless: 30 diferă de cele din v0.1.0. Cele două ale paginii de login nu au text în `text-500` și au ieșit identice, octet cu octet, deci în rest nimic nu s-a mișcat. `check-collation.sh` 3 verifică token-urile, CSS-ul construit, capturile și acest document.

## Verificate de mână (axe le-a lăsat „de verificat”)

- Butoanele pline (`kb-default`, `kb-danger`): gradient, deci axe nu află fundalul. UI §2.2 le dă 5,4 și 6,6:1 (4,8 și 5,8 în vârful gradientului).
- Meniul clopoțelului pe sticlă (`kb-glass`): `text-600` pe panou (alb 72% în light, #161f36 72% în dark): ~5,4:1 în light; 6,9:1 în dark, 5,8:1 pe un rând necitit (#1e2a4a).
- Valoarea din `mat-select`: `text-700` pe fundalul câmpului.
- `aria-hidden-focus` în spatele panoului task-ului: Material ascunde pagina de sub un dialog modal și ține focusul în el.
- `aria-controls` al clopoțelului: id-ul meniului există doar cât meniul e deschis.

## `prefers-reduced-motion`

Măsurat în Edge headless, pe panoul principal, cu API-ul încetinit la 3 s, ca skeleton-urile să rămână pe ecran:

|                                   | `no-preference`                 | `reduce`                               |
| --------------------------------- | ------------------------------- | -------------------------------------- |
| Skeleton-uri pe ecran             | 38, fiecare cu shimmer de 1,2 s | 38, nicio animație (`animation: none`) |
| Link-urile din sidebar, rândurile | 120 ms                          | 0 s                                    |
| Câmpuri, `kb-filter-chip`         | 120 ms                          | 0 s                                    |

În Browser pane, cu `reduce`, niciun element din cele 16 ecrane nu mai are o tranziție, și nicio animație nu rulează după încărcare. Board-ul nu alunecă și nu pulsează sub `reduce` (`board-page.ts`, grupul 14), iar Material își oprește singur animațiile.

## Grupul 22: coloanele fixe, estimarea, timpul lucrat și setările generale

Făcută pe 2026-11-11, pe `feature/fixed-columns`, după task-urile de frontend ale grupului.

- **Datele**: `scripts/demo-data.sh` de acum (11 task-uri cu estimare, PORT-3 pe pauză cu motivul ei, PORT-9 în „În review”) pe un API local în Production, pe o bază proprie, cu verificarea întârziatelor la un minut, ca în 19b; aplicația din `ng serve`, cu proxy spre el. Datele s-au făcut noaptea, în afara programului de lucru, deci timpul lucrat al task-urilor e 0; ca secțiunea „Estimare și timp lucrat” să aibă un rând, TER-6 a fost terminat cu programul pus pe toată ziua cât s-a mutat (36 de secunde lucrate), apoi programul a revenit la luni–vineri, 08:30–16:30.
- **Capturile**: din Edge headless condus prin protocolul DevTools, la 1440×900, cu `prefers-reduced-motion: reduce` și `prefers-color-scheme` emulate, și cu `--lang=ro-RO`, ca orele din `<input type="time">` să fie pe 24 de ore, ca la un browser românesc. Toate refăcute, pentru că sidebar-ul adminului are acum „Setări generale”; două noi: `7.8-rapoarte-estimare` (pagina de rapoarte derulată la secțiunea nouă) și `7.9-setari-generale`.
- **axe-core** 4.14, cu aceleași reguli ca în 19b, rulat pe fiecare captură, în ambele teme, și în Browser pane pe stările care nu sunt în capturi: sheet-urile de estimare și de pauză deschise, coloana „Arhivate” deschisă și strânsă, cu un card arhivat, panoul unui task pe pauză.

| Ecranul                                       | Light                                                      | Dark        |
| --------------------------------------------- | ---------------------------------------------------------- | ----------- |
| Toate cele 18, în afara celor de mai jos      | 0 încălcări                                                | 0 încălcări |
| 7.4 Board (`7.4-board`)                       | `label-content-name-mismatch` pe carduri, acceptat în §7.4 | la fel      |
| 7.5 Panoul task-ului, 7.6 meniul clopoțelului | `region` pe overlay-ul Material, acceptat în §6.0.5        | la fel      |
| 7.9 Setări generale (`7.9-setari-generale`)   | `label-content-name-mismatch` pe „Ma” și „Mi”, în Blocked  | la fel      |
| Sheet-urile de estimare și de pauză           | `region` pe overlay, acceptat în §6.0.5                    | la fel      |
| „Arhivate”, deschisă și strânsă               | doar numele cardurilor, ca pe board                        | la fel      |

Contrastul măsurat în Browser pane, pe fundalul coloanei (`color-mix(navy-900 4%, surface-50)`, #ebeff9 light, #181f32 dark), și din `_tokens.scss` de `check-columns.sh` 5, fără token-uri noi:

| Coloana  | Bara și iconița    | Light  | Dark   |
| -------- | ------------------ | ------ | ------ |
| Backlog  | `--kb-text-500`    | 4,37:1 | 5,27:1 |
| În lucru | `--kb-accent-600`  | 4,73:1 | 5,53:1 |
| În pauză | `--kb-warning-600` | 4,73:1 | 9,84:1 |
| Gata     | `--kb-success-600` | 4,74:1 | 9,43:1 |
| Arhivate | `--kb-text-600`    | 4,86:1 | 6,74:1 |

Rândul cu motivul pauzei de pe card: textul (`text-600`) 5,57:1 light și 6,71:1 dark, iconița (`warning-600`) 5,43:1 și 9,80:1, pe card.

Găsite și reparate tot atunci, din capturi: rândul de jos al cardului ieșea din card când avea deadline, timpul lucrat și numerele (oamenii erau împinși afară), acum trece pe al doilea rând, cu oamenii tot la dreapta; „Fus orar” se repeta pe rândul lui din pagina de setări; `ArchivedTaskDto` trimitea prioritatea ca număr (cardul arhivat nu se desena), reparat în commit-ul task-ului din backend.

Mișcarea: singura animație nouă e iconița care se rotește pe „Reîncarcă” cât citește, oprită sub `prefers-reduced-motion: reduce`; în rest, regula din `styles.scss` duce orice tranziție la 0 ms, iar banda „Arhivate” se deschide fără tranziție.

## Grupul 23: coloanele, tragerea lor și reparările grupului 22

Făcută pe 2026-11-11, pe `feature/columns-manage`, pe datele lui `scripts/demo-data.sh` de acum, pe un API local în Development, pe o bază proprie, cu aplicația din `ng serve`; pe PORT s-a mai adăugat coloana „Doar arhivate”, cu un singur task, arhivat.

- **axe-core** 4.14, rulat în Browser pane cu toate regulile, și cu `label-content-name-mismatch` pornită explicit (e experimentală), în light și în dark.
- **Setări generale** (`/settings`): fiecare zi are numele întreg ca text ascuns vizual și prescurtarea cu `aria-hidden`, fără `aria-label` (UI §7.9), deci numele citit e cel întreg și cuprinde ce se vede. 0 încălcări în light și în dark; contraproba, o copie a chip-ului „Ma” cu marcajul vechi (`aria-label="Marți"`, prescurtarea citită), pică `label-content-name-mismatch`.
- **Board** (PORT, cu „Arhivate” deschisă și strânsă, după tragerea coloanelor și dialogul „Coloana «X» are task-uri”): doar `label-content-name-mismatch` pe cele 6 carduri ale board-ului, acceptat în §7.4, în ambele teme; capul unei coloane proprii are cursorul `grab`, al celor fixe nu.

| Ecranul                           | Light                                                      | Dark        |
| --------------------------------- | ---------------------------------------------------------- | ----------- |
| 7.9 Setări generale (`/settings`) | 0 încălcări                                                | 0 încălcări |
| 7.4 Board, „Arhivate” deschisă    | `label-content-name-mismatch` pe carduri, acceptat în §7.4 | la fel      |

Captura `7.8-rapoarte-estimare` (light și dark) e refăcută după ce secțiunea „Estimare și timp lucrat” își scrie duratele doar în ore și minute (UI §7.8), pe datele capturilor grupului 22 (aceeași bază, `kanabol_probe_g22_shots`), din același Edge headless, cu axe-core: 0 încălcări în ambele teme. Datele n-au nicio durată de o zi sau mai mult, deci captura arată ca înainte, cu versiunea de acum în sidebar; specurile paginii au o secțiune cu 40 h 30 min, 50 h și o depășire de 25 h 15 min.

## Grupul 29: pagina de chat și costurile

Făcută pe 2026-12-05, pe `feature/chat-page`, după task-urile de frontend ale grupului.

- **Datele**: `scripts/demo-data.sh` pe un API local în Production, pe o bază proprie (`kanabol_probe_g29_shots`), cu vectorizarea și chat-ul pornite și trimise la doi înlocuitori în Node, ca în `scripts/check-chat.sh`: al lui Azure dă vectori după cuvintele a cinci teme, iar al modelului de chat caută cu întrebarea și răspunde cu task-urile găsite care țin de tema ei. Patru întrebări puse prin API fac patru conversații; limita lunară e 10 USD. Ca graficul costurilor să aibă mai multe luni, apelurile din iulie până în noiembrie și câteva din decembrie sunt puse direct în `chat_calls` și `embedding_calls`, cu tokeni și costuri din aceleași prețuri. Nicio cerere n-a ajuns la un model real.
- **Capturile**: din Edge headless condus prin protocolul DevTools, la 1440×900, cu `prefers-reduced-motion: reduce` și `prefers-color-scheme` emulate și cu `--lang=ro-RO`, ca în grupul 22. `7.10-chat` e conversația „Ce task-uri avem despre facturi și PDF-uri?”, deschisă, cu lista celor patru; `7.11-costuri-chat` e pagina de costuri pe luni.
- **axe-core** 4.14, cu regulile din 19b și cu `label-content-name-mismatch` pornită explicit, pe fiecare captură, în ambele teme, și pe stările care nu sunt în capturi: „Cum a căutat” deschis, conversația nouă (`/chat`), o conversație negăsită, costurile pe zile și, cu API-ul pornit din nou cu limita sub costul lunii, banner-ul „Chat-ul e oprit până luna viitoare…” cu câmpul dezactivat și „Rămas” în danger-600, cu iconița `block`.

| Ecranul                                                        | Light       | Dark        |
| -------------------------------------------------------------- | ----------- | ----------- |
| 7.10 Chat (`/chat/:id`)                                        | 0 încălcări | 0 încălcări |
| 7.11 Costuri chat (`/chat/costs`)                              | 0 încălcări | 0 încălcări |
| „Cum a căutat” deschis, conversația nouă, conversația negăsită | 0 încălcări | 0 încălcări |
| Costuri chat pe zile (`/chat/costs?by=day`)                    | 0 încălcări | 0 încălcări |
| Limita atinsă: banner-ul pe chat, „Rămas” pe costuri           | 0 încălcări | 0 încălcări |

Găsită și reparată tot atunci, din capturi: în lista conversațiilor, un titlu lung trecea de marginea cardului, fără „…”. O a doua regulă `.row`, a rândului de sub câmp, făcea flex și rândurile listei, iar link-ul creștea cât textul; rândul de sub câmp e acum `.controls`, iar titlul se taie cu „…”, cu tot titlul în tooltip.

Mișcarea: pulsul lui „Caută în task-uri…” se oprește sub `prefers-reduced-motion: reduce`; în rest, regula din `styles.scss` duce orice tranziție la 0 ms.

## Grupul 33: modelele de chat

Făcută pe 2026-12-05, pe `feature/chat-models`, după task-urile de frontend ale grupului.

- **Datele**: o copie a bazei capturilor din grupul 29 (`kanabol_probe_g33_shots`, din `kanabol_probe_g29_shots`), pe un API local în Production cu trei modele, Haiku 5.5, Sonnet 5.5 și Opus 5.5, cu prețurile din `.env.example`, trimise la doi înlocuitori în Node, ca în grupul 29; limita lunară e 10 USD. Adminul, care are `chat.choose_model` prin seed, a ales Sonnet 5.5 ca model prestabilit, iar conversația „Ce task-uri avem despre facturi și PDF-uri?” a fost pusă din nou, pe el; celelalte trei sunt de dinainte de grup și n-au model. Ca „Pe modele” să aibă trei rânduri, 48 de apeluri pe Opus 5.5, din 20 noiembrie, și 120 pe Haiku 5.5, din decembrie, sunt puse direct în `chat_calls`, cu tokeni și costuri din prețurile lor; apelurile din grupul 29 sunt pe Sonnet 5.5. Nicio cerere n-a ajuns la un model real.
- **Capturile**: din Chrome headless condus prin protocolul DevTools (Edge-ul mașinii era în actualizare, fără executabil), la 1440×900, cu `prefers-reduced-motion: reduce` și `prefers-color-scheme` emulate și cu `--lang=ro-RO`, pe build-ul de producție servit cu `/api` trimis la API. `7.9-setari-generale` are acum și cardul „Model de chat”, cu Sonnet 5.5 ales și prețurile lui de listă; `7.10-chat` e conversația despre facturi, cu „Model: Sonnet 5.5” lângă „Și arhivatele”; `7.11-costuri-chat` e pagina de costuri pe luni, cu „Pe modele, în ultimele 12 luni” între note și grafic.
- **axe-core** 4.14, cu regulile din 19b și cu `label-content-name-mismatch` pornită explicit, pe fiecare captură, în ambele teme, și pe stările care nu sunt în capturi: cardul cu alt model ales și „Salvează” activ, „Cum a căutat” deschis, cu „Model: Sonnet 5.5.”, conversația nouă (`/chat`) cu meniul modelelor deschis și costurile pe zile.

| Ecranul                                                   | Light                                   | Dark        |
| --------------------------------------------------------- | --------------------------------------- | ----------- |
| 7.9 Setări generale (`/settings`)                         | 0 încălcări                             | 0 încălcări |
| 7.10 Chat (`/chat/:id`)                                   | 0 încălcări                             | 0 încălcări |
| 7.11 Costuri chat (`/chat/costs`)                         | 0 încălcări                             | 0 încălcări |
| Cardul „Model de chat” cu Opus 5.5 ales, „Salvează” activ | 0 încălcări                             | 0 încălcări |
| „Cum a căutat” deschis, cu modelul întrebării             | 0 încălcări                             | 0 încălcări |
| Conversația nouă, cu meniul modelelor deschis             | `region` pe overlay, acceptat în §6.0.5 | la fel      |
| Costuri chat pe zile (`/chat/costs?by=day`)               | 0 încălcări                             | 0 încălcări |

Din capturi n-a ieșit nimic de reparat. Meniul modelelor are bifa în fața celui ales și „prestabilit” după Sonnet 5.5; un model fără bifă își ține locul ei gol, ca numele să rămână aliniate.

## Grupul 30: lărgirea chat-ului

Făcută pe 2026-12-06, pe `feature/chat-measure`, după task-urile de frontend ale grupului.

- **Datele**: o copie a bazei capturilor din grupul 33 (`kanabol_probe_g30_shots`, din `kanabol_probe_g33_shots`), pe un API local în Production cu cele trei modele ale grupului 33 și cu fișierele pornite (`Embeddings:FilesEnabled`), trimise la doi înlocuitori în Node: al lui Azure dă vectori după cuvintele a opt teme, iar al modelului de chat caută cu întrebarea și răspunde cu task-urile găsite într-un comentariu sau într-un fișier care vorbesc de PDF. Pe PORT-2 e un comentariu al lui Dan Ionescu din 12 noiembrie, iar pe PORT-3 fișierul `cerinte-pdf-factura.md`, citit într-o bucată. Conversația „Ce task-uri avem despre facturi și PDF-uri?” are acum și a doua întrebare, „Și care sunt cerințele pentru PDF-ul facturii?”, pusă prin API pe Sonnet 5.5. Nicio cerere n-a ajuns la un model real.
- **Capturile**: din Chrome headless condus prin protocolul DevTools, la 1440×900, cu `prefers-reduced-motion: reduce` și `prefers-color-scheme` emulate, cu `--lang=ro-RO` și cu ora Bucureștiului, pe build-ul de producție servit cu `/api` trimis la API, ca în grupul 33. `7.10-chat` e conversația despre facturi, derulată la capăt: al doilea răspuns, cu sursele PORT-3, „În fișierul cerinte-pdf-factura.md”, și PORT-2, „Într-un comentariu · Dan Ionescu · 12.11.2026”, iar sub câmp „Chat-ul ține minte ultimele 5 întrebări din conversația aceasta.”
- **axe-core** 4.14, cu regulile din 19b și cu `label-content-name-mismatch` pornită explicit, pe captură, în ambele teme, și pe stările care nu sunt în ea: „Cum a căutat” deschis pe al doilea răspuns, cu „5 găsite · 3 în comentarii · 1 într-un fișier”, și conversația nouă (`/chat`), care spune că chat-ul caută în task-uri „cu comentariile și fișierele lor”.

| Ecranul                                                         | Light       | Dark        |
| --------------------------------------------------------------- | ----------- | ----------- |
| 7.10 Chat (`/chat/:id`), cu surse dintr-un comentariu și fișier | 0 încălcări | 0 încălcări |
| „Cum a căutat” deschis, cu cele găsite în comentarii și fișiere | 0 încălcări | 0 încălcări |
| Conversația nouă, care numește fișierele                        | 0 încălcări | 0 încălcări |

Găsită și reparată tot atunci, din capturi, primele cu două întrebări într-o conversație: o conversație mai lungă decât fereastra creștea pagina în loc să se deruleze în cardul ei, iar câmpul ieșea din fereastră. Rândul grilei lua înălțimea conversației, pentru că cardul ei avea `min-height: auto`; acum are `min-height: 0`, iar rândul e cât îl lasă pagina. `scripts/check-chat-measure.sh` 6 verifică regula, pe care specurile din jsdom n-o pot vedea.

Mișcarea: grupul n-a adăugat nicio tranziție sau animație; rândul mai înalt al unei surse găsite e doar layout.

## Grupul 32: întoarcerea în Backlog

Făcută pe 2026-12-06, pe `feature/backlog-return`, după task-urile de frontend ale grupului.

- **Datele**: `scripts/demo-data.sh` pe un API local în Production, pe o bază proprie (`kanabol_review_g32`, ștearsă după recenzie); aplicația din `ng serve`, cu proxy spre el. PORT-6, în „În lucru”, a fost întors în Backlog din tastatură (`Space`, `←`, `Space`), cu motivul „Fereastra de mentenanță s-a mutat după lansare”.
- **Capturile**: niciuna refăcută. `scripts/demo-data.sh` nu întoarce niciun task, deci niciun ecran din §7 nu s-a schimbat pe datele capturilor; `scripts/check-backlog-return.sh` 3 verifică asta.
- **axe-core** 4.14, cu regulile din 19b și cu `label-content-name-mismatch` pornită explicit, în Browser pane, la 1440×900, pe stările grupului: sheet-ul „De ce întorci «PORT-6» în «Backlog»?”, gol și cu eroarea „Scrie motivul întoarcerii.”, board-ul cu PORT-6 întors, panoul lui, cu „Motivul întoarcerii” sub „Stare”, și tab-ul „Istoric”, cu „a întors task-ul: «…»”, apoi panoul lui PORT-1, din „În lucru”, cu selectul „Stare” deschis, toate coloanele active, și sheet-ul întoarcerii deschis din el, peste panou.

| Starea                                            | Light                                                      | Dark                                    |
| ------------------------------------------------- | ---------------------------------------------------------- | --------------------------------------- |
| Sheet-ul întoarcerii, gol și cu eroarea           | `region` pe overlay, acceptat în §6.0.5                    | la fel                                  |
| Board-ul cu PORT-6 întors în Backlog              | `label-content-name-mismatch` pe carduri, acceptat în §7.4 | la fel                                  |
| Panoul lui PORT-6, cu „Motivul întoarcerii”       | `region` pe overlay, acceptat în §6.0.5                    | la fel                                  |
| Tab-ul „Istoric”, cu linia întoarcerii            | `region` pe overlay, acceptat în §6.0.5                    | la fel                                  |
| Selectul „Stare” deschis, apoi sheet-ul din panou | nerulat: același sheet, rulat mai sus în ambele teme       | `region` pe overlay, acceptat în §6.0.5 |

Rândul cu motivul întoarcerii de pe card, măsurat în Browser pane și din `_tokens.scss` de `check-backlog-return.sh` 2, fără token-uri noi: iconița `undo` (`text-500`) 5,01:1 light și 5,25:1 dark, textul (`text-600`) 5,57:1 și 6,71:1, pe card (`surface-0`); pe fundalul de hover (`tint-100`), iconița 4,51:1 și 4,54:1. Rămase „de verificat” la axe, ca în 19b: `aria-hidden-focus` pe pagina de sub un dialog și pe ancorele capcanei de focus, `color-contrast` pe butonul plin, cu gradient, și pe punctul decorativ dintre autor și timp în „Istoric”.

Verificate de mână tot atunci: „Renunță” pe sheet-ul din panou pune selectul înapoi pe „În lucru” fără nicio cerere; după întoarcere, PORT-6 își păstrează estimarea de 8 h.

Mișcarea: grupul n-a adăugat nicio tranziție sau animație.

## Grupul 34: dificultatea și durata în chat

Făcută pe 2026-12-07, pe `feature/task-estimate`, după task-ul de frontend al grupului.

- **Datele**: `scripts/search-data.sh`, care rulează întâi `scripts/demo-data.sh`, pe un API local în Production, pe o bază proprie (`kanabol_review_g34`, ștearsă după recenzie), apoi `scripts/report-data.sql`, care dă celor 60 de task-uri terminate ale proiectelor FAC, MAG, RU, INF și SUP timp lucrat și estimări. Vectorizarea și chat-ul trimise la doi înlocuitori în Node, ca în `scripts/check-chat-estimate.sh`: al lui Azure dă vectori după cuvintele a douăsprezece teme, iar al modelului de chat cere `estimate_task` și scrie răspunsul în formele din UI §7.10, cu cifrele primite. O conversație cu două întrebări, puse prin API pe Sonnet 5.5: „Cât ar dura FAC-13, după task-urile asemănătoare terminate?”, după cheie, și una despre un task încă necreat, după un text de 120 de caractere. Aplicația din `ng serve`, cu proxy spre acel API. Nicio cerere n-a ajuns la un model real.
- **Capturile**: niciuna refăcută. `7.10-chat` e o conversație cu „Cum a căutat” închis, cum pornește la orice răspuns, deci rândul duratei nu se vede în ea, iar conversația nouă nu e printre capturi; `scripts/check-chat-estimate.sh` 5 verifică asta.
- **axe-core** 4.14, cu regulile din 19b și cu `label-content-name-mismatch` pornită explicit, în Browser pane, la 1440×900, pe stările grupului: conversația cu „Cum a căutat” deschis la ambele răspunsuri, cu „Durata unui task · FAC-13 · 10 asemănătoare” și „Durata unui task · „Importul extraselor de cont de la a doua bancă, în formatul MT940, potrivite aut…” · 10 asemănătoare”, tăiat la 80 de caractere, și conversația nouă (`/chat`), care se încheie cu „Poți întreba și cât de greu e un task sau cât ar dura.”.

| Starea                                                    | Light       | Dark        |
| --------------------------------------------------------- | ----------- | ----------- |
| 7.10 Chat (`/chat/:id`), „Cum a căutat” cu rândul duratei | 0 încălcări | 0 încălcări |
| Conversația nouă, cu propoziția despre dificultate        | 0 încălcări | 0 încălcări |

Rândul „prea puține pentru o durată” nu apare pe datele de probă: cu 60 de task-uri terminate cu timp lucrat, căutarea dă mereu 10 asemănătoare. Formele lui, cu 0, 1 și 2, sunt în specurile din `chat-details.spec.ts`; e un rând de text în aceeași listă, cu aceleași culori.

Din recenzie n-a ieșit nimic de reparat: rândul duratei încape pe un rând la 1440 px, iar propoziția nouă stă sub prima, în același text centrat.

## Grupul 35: răspunsul care curge pe ecran

Făcută pe 2026-12-07, pe `feature/answer-stream`, după task-ul de frontend al grupului.

- **Datele**: o copie a bazei capturilor din grupul 30 (`kanabol_probe_g35_shots`, din `kanabol_probe_g30_shots`, ștearsă după recenzie), pe un API local în Production cu cele trei modele ale grupului 33 și cu fișierele pornite, trimise la doi înlocuitori în Node: al lui Azure, ca în grupul 30, și unul al modelului de chat care scrie ca API-ul Messages când i se cere stream-ul, ca în `scripts/check-chat-stream.sh`: cere `get_task` pe PORT-3 și PORT-2, apoi scrie răspunsul câte trei cuvinte la 150 ms și se ține la jumătatea lui până e lăsat sau până API-ul închide apelul. Aplicația din `ng serve`, cu proxy spre acel API. Nicio cerere n-a ajuns la un model real.
- **Capturile**: din Chrome headless condus prin protocolul DevTools, la 1440×900, cu `prefers-reduced-motion: reduce` și `prefers-color-scheme` emulate, cu `--lang=ro-RO`, cu ora Bucureștiului și fără bare de derulare, ca în grupul 30. `7.10-chat-curge` e conversația despre facturi cu a treia întrebare, „Care dintre ele mai sunt de făcut și în ce stare sunt?”, al cărei răspuns curge: întrebarea sus în card, textul crescut până la jumătatea celui de-al doilea punct, cu `aria-busy`, câmpul și „Și arhivatele” dezactivate, „Oprește” în locul lui „Trimite”. `7.10-chat` rămâne cum era: o conversație fără un răspuns care curge arată la fel.
- **Proxy-ul de dezvoltare** trimite bucățile pe loc: prin `ng serve`, textul a crescut cu câte o bucată la 160–170 ms, cât le dă înlocuitorul. nginx îl verifică `scripts/check-chat-stream.sh` 3.
- **axe-core** 4.14, cu regulile din 19b și cu `label-content-name-mismatch` pornită explicit, din același Chrome, în ambele teme, pe captură și pe stările care nu sunt în ea: răspunsul oprit după text, cu „Ai oprit răspunsul aici.” și sursele din textul venit, cel oprit înainte de primul text, cu „Ai oprit răspunsul înainte să înceapă.” și fără surse, și legătura pierdută după primul text, cu întrebarea în balonul ei și nota `cloud_off`, „S-a pierdut legătura cu serverul. …”, câmpul gol.

| Starea                                                   | Light       | Dark        |
| -------------------------------------------------------- | ----------- | ----------- |
| 7.10 Chat (`/chat/:id`), răspunsul care curge, „Oprește” | 0 încălcări | 0 încălcări |
| Răspunsul oprit după text („Răspuns oprit.”)             | 0 încălcări | 0 încălcări |
| Răspunsul oprit înainte de primul text                   | 0 încălcări | 0 încălcări |
| Legătura pierdută după primul text                       | 0 încălcări | 0 încălcări |

Rămase „de verificat” la axe, ca în 19b: `color-contrast` pe butonul plin, cu gradient, și pe sursele răspunsului de dinainte, ieșite din vederea cardului derulat.

Găsite și reparate tot atunci, din capturi:

- La primul text, pagina derula la începutul răspunsului, dar conversația se termina cu primul lui rând, deci nu putea derula până acolo: începutul rămânea pe marginea de jos a cardului, iar textul creștea sub ea, nevăzut. Acum, la primul text, întrebarea urcă sus în card, cu începutul răspunsului sub ea, iar sub conversație se face loc cât să poată urca. Locul rămâne până la următoarea întrebare, ca răspunsul întreg care îl înlocuiește la capăt pe cel care curge să nu miște pagina; la o cădere și la altă conversație pleacă. Specul „takes the question to the top at the first text, with room under it, until the next question” ține regula, cu înălțimile date în test, pentru că jsdom n-are layout.
- Regiunea `aria-live` a paginii stătea în cardul derulat, dar poziționată față de pagină: cât conversația nu era la capăt, ieșea sub fereastră și dădea paginii din jur o bară de derulare. Era așa din grupul 29, când omul derula în sus; locul de sub răspunsul care curge o arăta la fiecare răspuns. Regiunea stă acum după cardul derulat.

Găsit și lăsat: prin `ng serve`, un API oprit la jumătatea unui răspuns lasă pagina să aștepte, cu „Oprește”, pentru că proxy-ul de dezvoltare (al lui Vite) nu închide un răspuns început; nginx îl închide, iar pagina arată atunci nota legăturii pierdute. Starea a fost văzută oprind `ng serve`, care închide legătura browserului.

Mișcarea: grupul n-a adăugat nicio tranziție sau animație. Spinner-ul lui „Trimite” a plecat, iar textul crește fără cursor; pulsul lui „Caută în task-uri…” se oprește ca înainte sub `prefers-reduced-motion: reduce`.

Mișcarea: grupul n-a adăugat nicio tranziție sau animație.
