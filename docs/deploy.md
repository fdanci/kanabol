# Instalarea pe server

Pașii de mai jos pun Kanabol pe serverul din rețeaua internă și îl țin la zi. Serverul are o clonă a repo-ului și își construiește singur imaginile, fără registry (`docs/SPEC.md` §13.5). Toate comenzile rulează pe server, din rădăcina clonei.

## Ce trebuie pe server

- Linux cu Docker Engine și pluginul `docker compose` (v2.24 sau mai nou), `git`, `openssl` și `cron`.
- Porturile 80 și 443 libere. Pe 80 nginx doar trimite spre HTTPS.
- Un nume sau o adresă fixă prin care colegii ajung la server, de exemplu `kanabol.local` și `10.0.0.10`.
- Utilizatorul care rulează pașii are voie să folosească Docker și `git config user.email` setat, pentru tag-urile pe care le pune `release.sh`.

## Prima instalare

### 1. Clona

```sh
git clone <adresa repo-ului> /srv/kanabol
cd /srv/kanabol
git checkout main
```

`/srv/kanabol` e doar un exemplu; restul pașilor rulează din folderul clonei.

### 2. `.env`

```sh
cp .env.example .env
chmod 600 .env
```

Apoi completează fiecare valoare în `.env`:

- `POSTGRES_PASSWORD`: parola bazei de date, de exemplu din `openssl rand -base64 24`.
- `JWT_SECRET`: cheia care semnează sesiunile, din `openssl rand -base64 48`.
- `SEQ_ADMIN_HASH`: hash-ul parolei de admin din Seq, nu parola. Se face cu `echo '<parola>' | docker run --rm -i datalust/seq config hash`.
- `ADMIN_INITIAL_PASSWORD`: parola primului cont, `admin@kanabol.local`, de cel puțin 10 caractere. La prima intrare contul o schimbă.

`KANABOL_VERSION` îl scrie `release.sh` la pasul 4. `.env` rămâne doar pe server: git îl ignoră.

### 3. Certificatele

Cu toate numele și adresele prin care colegii ajung la server:

```sh
scripts/make-certs.sh kanabol.local kanabol 10.0.0.10
```

Scriptul face în `certs/` CA-ul propriu și certificatul serverului. `docs/tls.md` spune ce fișier pleacă la colegi și ce nu părăsește serverul.

### 4. Imaginile

```sh
scripts/release.sh v1.4.0
```

Versiunea e cea a commit-ului din `main`, ultimul tag (`git describe --tags`): `APP_VERSION` din `frontend/src/app/core/layout/sidenav.ts`, pe care o arată sidebar-ul, și tag-ul implicit al imaginilor din `compose.prod.yaml`. `release.sh` verifică întâi că clona e pe `main`, curată și la un commit de pe `origin/main`, și că versiunea cerută e cea din cele două fișiere, apoi construiește `kanabol-api:v1.4.0` și `kanabol-web:v1.4.0`, pune tag-ul git adnotat dacă lipsește (`v1.4.0` vine deja cu `git pull`) și scrie `KANABOL_VERSION=v1.4.0` în `.env`. Construiește și imaginea bazei, `kanabol-postgres:17.11-pgvector0.8.7`: PostgreSQL cu extensia `pgvector`, compilată din sursă (`docs/SPEC.md` §19.1). O face doar prima dată și apoi doar când s-a schimbat `database/`, deci o versiune nouă nu repornește baza degeaba. `compose.prod.yaml` nu construiește nimic. `release.sh` nu pornește nimic: la final spune comanda de la pasul următor. Prima construcție durează câteva minute.

### 5. Pornirea

```sh
docker compose -f compose.yaml -f compose.prod.yaml up -d
docker compose -f compose.yaml -f compose.prod.yaml ps
```

La prima pornire API-ul face baza de date și contul `admin@kanabol.local`, cu parola din `ADMIN_INITIAL_PASSWORD`. Deschide `https://kanabol.local` (după pasul 8 browserul nu mai avertizează), intră cu acest cont și alege parola nouă.

Containerele repornesc singure după un restart al serverului (`restart: unless-stopped`).

### 6. Retenția Seq

Seq păstrează logurile în volumul lui și trebuie să le șteargă după 30 de zile. Setarea se face o dată pentru fiecare volum nou. În producție Seq nu are port publicat, deci scriptul îl atinge la adresa containerului, de pe server:

```sh
seq_ip=$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' \
  "$(docker compose -f compose.yaml -f compose.prod.yaml ps -q seq)")
scripts/seq-retention.sh "http://$seq_ip"
```

Scriptul cere parola de admin din Seq, cea din care ai făcut `SEQ_ADMIN_HASH`. Interfața Seq se vede de pe un calculator al echipei printr-un tunel SSH: `ssh -L 5341:<seq_ip>:80 <server>`, apoi `http://localhost:5341`.

### 7. Backup-ul de noapte

Linia de cron și restaurarea sunt în `docs/backup.md`:

```cron
0 2 * * * cd /srv/kanabol && scripts/backup.sh >/dev/null 2>&1
```

### 8. `ca.crt` la colegi

Fiecare coleg importă o dată `certs/ca.crt`, după `docs/tls.md`. `certs/ca.key` nu pleacă de pe server.

## Actualizarea la o versiune nouă

Pe calculatorul de lucru, versiunea nouă intră în `main` după gate (`docs/SPEC.md` §14), cu tag-ul ei împins. Commit-ul pe care îl etichetează tag-ul schimbă versiunea, în același commit, în două locuri (`docs/SPEC.md` §13.5): `APP_VERSION` din `frontend/src/app/core/layout/sidenav.ts`, pe care o arată sidebar-ul, și tag-ul implicit al ambelor imagini din `compose.prod.yaml`:

```text
export const APP_VERSION = '0.2.0';
```

```text
    image: kanabol-api:${KANABOL_VERSION:-v0.2.0}
    image: kanabol-web:${KANABOL_VERSION:-v0.2.0}
```

`scripts/check-docker.sh 3` și `scripts/check-release.sh 2` pică dacă cele două nu se potrivesc. Tag-ul se pune apoi pe commit-ul din `main` care le are:

```sh
git tag -a v0.2.0 -m "Kanabol v0.2.0"
git push origin main v0.2.0
```

Pe server, întâi backup-ul și codul nou, apoi ce s-a schimbat în `.env.example` de la versiunea de acum, cea din `KANABOL_VERSION` din `.env` (aici `v0.1.2`):

```sh
scripts/backup.sh
git pull
git diff v0.1.2 HEAD -- .env.example
```

O variabilă nouă se trece în `.env` înainte de `up -d` dacă e obligatorie sau dacă e a unei funcții pornite pe server. API-ul verifică la pornire setările funcțiilor pornite și nu pornește fără ele: de exemplu, cu `CHAT_ENABLED=true`, fără niciun model de chat, cu unul completat pe jumătate sau fără limita lunară (`docs/SPEC.md` §20.6, §23.5, §25.1). Apoi:

```sh
scripts/release.sh v0.2.0
docker compose -f compose.yaml -f compose.prod.yaml up -d
```

`up -d` reface containerele `api` și `web`, cu imaginile noi, iar pe `postgres` doar când `release.sh` a construit o imagine nouă a bazei. API-ul aplică singur migrările noi la pornire. Datele rămân în volume.

Fără tag-ul împins, `release.sh` îl pune singur pe server și spune cum se împinge. O versiune pe care `APP_VERSION` sau `compose.prod.yaml` n-o au o refuză înainte să construiască, să pună tag-ul sau să schimbe `.env`: un tag pus pe un commit care n-a schimbat versiunea nu se instalează, deci versiunea se schimbă în commit-ul etichetat, nu după el.

### De la `v1.3.0` la `v1.4.0`

`v1.4.0` aduce întoarcerea unui task început înainte de În lucru, cu motivul ei, dificultatea și durata unui task în chat (`docs/SPEC.md` §27) și răspunsul chat-ului care curge pe ecran, cu „Oprește” (§28). `.env.example` n-are nicio variabilă nouă, iar `database/` nu s-a schimbat, deci `release.sh` nu reface imaginea bazei. Migrarea nouă, `AddTaskReturnReason`, o aplică API-ul la pornire. nginx-ul nou e în imaginea `web`: trimite răspunsul chat-ului pe loc, fără să-l adune.

### De la `v1.2.0` la `v1.3.0`

`v1.3.0` aduce căutarea după înțeles și chat-ul (`docs/SPEC.md` §19–§26), oprite până le pornește `.env`. `git diff v1.2.0 HEAD -- .env.example` arată variabilele noi, niciuna obligatorie:

```text
EMBEDDINGS_ENABLED, EMBEDDINGS_MODEL, EMBEDDINGS_USD_PER_MILLION_TOKENS,
EMBEDDINGS_AZURE_ENDPOINT, EMBEDDINGS_AZURE_DEPLOYMENT, EMBEDDINGS_AZURE_API_KEY   vectorizarea și căutarea (§19.4)
EMBEDDINGS_FILES_ENABLED                                                           textul fișierelor în căutare (§26.4)
CHAT_ENABLED, CHAT_MONTHLY_LIMIT_USD, CHAT_ANTHROPIC_API_KEY                       chat-ul (§20.6, §23.5)
CHAT_MODEL_1_* … CHAT_MODEL_3_*                                                    modelele de chat (§25.1)
```

Fără ele, `v1.3.0` pornește ca `v1.2.0`, cu căutarea și chat-ul oprite. Baza trece oricum pe `kanabol-postgres`, ca în secțiunea următoare. `CHAT_ENABLED=true` cere vectorizarea pornită, cel puțin un model, limita lunară și cheia, iar `EMBEDDINGS_FILES_ENABLED=true` cere vectorizarea pornită. Cu ea, textul întreg al fișierelor `txt`, `md`, `pdf` și `docx` pleacă la Azure, pentru vectori, iar bucata găsită de o căutare, la modelul de chat (§26.9). De aceea rămâne oprită până hotărăște Florin. Un server de pe `v1.2.0` n-avea chat, deci modelele intră direct în locurile `CHAT_MODEL_1_*` … `CHAT_MODEL_3_*`, din `.env.example`, iar mutarea din „Prima actualizare cu mai multe modele de chat” nu-l privește.

### Prima actualizare cu `pgvector`

Până la `v1.2.0`, baza rula pe `postgres:17-alpine`. Versiunea care aduce căutarea după înțeles o mută pe `kanabol-postgres`, același PostgreSQL 17 cu extensia `pgvector`. Pașii sunt cei de mai sus. `release.sh` construiește și imaginea bazei, apoi `up -d` reface containerul `postgres` pe același volum, deci datele rămân. API-ul activează extensia la pornire, prin migrarea ei. După `up -d`, două verificări:

```sh
docker compose -f compose.yaml -f compose.prod.yaml exec -T postgres psql -U kanabol -d kanabol -Atc \
  "select extversion from pg_extension where extname = 'vector'"
docker compose -f compose.yaml -f compose.prod.yaml exec -T postgres psql -U kanabol -d kanabol -Atc \
  "select collversion = pg_collation_actual_version(oid) from pg_collation where collname = 'ro-x-icu'"
```

Prima trebuie să dea `0.8.7`. A doua dă `t` când ordinea românească (`ro-x-icu`) are aceeași versiune ca sub imaginea veche. Dacă dă `f`, imaginea veche avea altă versiune a bibliotecii ICU. Atunci cei trei indecși care folosesc colația, emailul utilizatorilor și numele rolurilor, se refac o singură dată:

```sh
docker compose -f compose.yaml -f compose.prod.yaml exec -T postgres psql -U kanabol -d kanabol \
  -c 'REINDEX INDEX ux_users_email' -c 'REINDEX INDEX ux_roles_name' -c 'REINDEX INDEX ux_roles_lower_name' \
  -c 'ALTER COLLATION pg_catalog."ro-x-icu" REFRESH VERSION'
```

### Prima actualizare cu mai multe modele de chat

Versiunea care aduce mai multe modele de chat (grupul 33, `docs/SPEC.md` §25.1) scoate din compose `CHAT_MODEL` și cele patru prețuri ale lui și citește modelele din trei locuri, `CHAT_MODEL_1_*` … `CHAT_MODEL_3_*`. Pe un server cu `CHAT_ENABLED=true`, modelul de acum se mută în primul loc înainte de `up -d`, cu două valori noi, numele afișat și efortul; altfel API-ul nu pornește, pentru că nu are niciun model:

```text
CHAT_MODEL                               →  CHAT_MODEL_1_ID
(nou)                                    →  CHAT_MODEL_1_NAME, de exemplu Opus 5.5
(nou)                                    →  CHAT_MODEL_1_EFFORT, medium pentru Opus 5.5, implicitul lui
CHAT_INPUT_USD_PER_MILLION_TOKENS        →  CHAT_MODEL_1_INPUT_USD_PER_MILLION_TOKENS
CHAT_OUTPUT_USD_PER_MILLION_TOKENS       →  CHAT_MODEL_1_OUTPUT_USD_PER_MILLION_TOKENS
CHAT_CACHE_WRITE_USD_PER_MILLION_TOKENS  →  CHAT_MODEL_1_CACHE_WRITE_USD_PER_MILLION_TOKENS
CHAT_CACHE_READ_USD_PER_MILLION_TOKENS   →  CHAT_MODEL_1_CACHE_READ_USD_PER_MILLION_TOKENS
```

Celelalte două modele intră în locurile 2 și 3, cu cele șapte valori ale lor; `.env.example` are id-urile, numele, efortul și prețurile citite pe 2026-12-05. Un loc lăsat gol de tot nu e model, iar unul completat pe jumătate oprește pornirea, cu mesajul care numește setarea: `Chat:Models:0:Name` e `CHAT_MODEL_1_NAME`, locul N din `.env` fiind elementul N-1 al listei. Ordinea locurilor e ordinea din pagini, iar primul e modelul prestabilit până îl alege Adminul (§25.2). Liniile vechi pot rămâne în `.env`, compose nu le mai citește, dar e mai limpede fără ele.

### Întoarcerea la versiunea de dinainte

Imaginile vechi rămân pe server (`docker images kanabol-api`). O versiune nouă poate să fi schimbat baza de date, deci întoarcerea merge cu backup-ul făcut înainte de actualizare:

1. În `.env`, `KANABOL_VERSION` înapoi la versiunea veche, de exemplu `v0.1.2`.
2. `scripts/restore.sh backups/kanabol-AAAA-LL-ZZ`, cu folderul de dinainte de actualizare. Scriptul pornește stack-ul cu versiunea din `.env`.

Baza rămâne pe imaginea din `compose.yaml`, care merge și cu versiunile de dinainte de `pgvector`. Un backup de dinainte nu are extensia, iar restaurarea lui o scoate din bază.

Imaginile de care nu mai e nevoie se șterg cu `docker rmi kanabol-api:v0.1.2 kanabol-web:v0.1.2`.

## Date de demonstrație

Pentru o instalare de probă sau o demonstrație, `scripts/demo-data.sh` umple Kanabol prin API: trei colegi (Ana Popescu, Dan Ionescu și Ioana Marin, cu adrese `@kanabol.local`), rolurile „Manager de proiect” și „Membru”, proiectele „Portal clienți” (`PORT`, cu o coloană „În review”) și „Aplicația de teren” (`TER`), 15 task-uri cu deadline-uri, unele întârziate și unele terminate, comentarii, un fișier și notificările pe care le fac. Nu e pentru un server cu munca reală a echipei.

Contul de admin trebuie să-și fi schimbat deja prima parolă. Parolele vin din variabile de mediu, deci scriptul nu întreabă nimic și nu le scrie nicăieri:

```sh
read -rs KANABOL_ADMIN_PASSWORD && export KANABOL_ADMIN_PASSWORD
read -rs KANABOL_DEMO_PASSWORD && export KANABOL_DEMO_PASSWORD
KANABOL_CACERT=certs/ca.crt scripts/demo-data.sh https://kanabol.local
```

`KANABOL_DEMO_PASSWORD` (cel puțin 10 caractere) e parola cu care intră Ana și Dan. Ioana o primește ca parolă inițială și o schimbă la prima intrare. Fără adresă, scriptul merge la `http://localhost:4200`, aplicația pornită local cu `ng serve`.

Rulat a doua oară, scriptul nu face nimic de două ori: găsește ce există după email, numele rolului, cheia proiectului și cheia task-ului, și adaugă doar ce lipsește.

Pentru încercarea căutării după înțeles (`docs/SPEC.md` §19.6), `scripts/search-data.sh` rulează întâi `demo-data.sh`, cu aceleași variabile, apoi adaugă 263 de task-uri în română, din `scripts/search-data.txt`, în șase proiecte: „Facturare” (`FAC`), „Magazin online” (`MAG`), „Resurse umane” (`RU`), „Infrastructură” (`INF`), „Suport clienți” (`SUP`) și „Site de prezentare” (`SITE`), arhivat. Vectorii îi face worker-ul vectorizării, când e pornită. Nici acest script nu face nimic de două ori, iar un proiect cu aceeași cheie, dar cu alt nume, îl oprește fără să-i adauge ceva:

```sh
KANABOL_CACERT=certs/ca.crt scripts/search-data.sh https://kanabol.local
```
