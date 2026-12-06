# 0018. Coloane fixe pe board

## Decizie
Fiecare proiect are patru coloane fixe pe board, în ordinea asta: „Backlog”, „În lucru”, „În pauză” și „Gata”. Ele nu se șterg, nu se redenumesc și nu se mută. Ownerul poate adăuga coloane proprii, dar numai între Backlog și Gata. A cincea coloană, „Arhivate”, o văd doar cei cu permisiunea `tasks.archive`.

- Un task nou pornește mereu în Backlog.
- Intrarea în „În lucru” cere o estimare, dacă task-ul n-are una.
- Intrarea în „În pauză” cere un motiv, care rămâne în istoricul task-ului.
- Un task ajuns în „În lucru” sau după ea, și unul din „Gata”, se întoarce în Backlog sau într-o coloană proprie dinaintea lui „În lucru” doar cu un motiv. Motivul se vede pe card și în panou cât task-ul stă în coloana în care a fost întors și rămâne în istoric. Timpul lucrat și estimarea rămân: timpul continuă la următoarea intrare în „În lucru”, iar estimarea nu se mai cere. Până la 2026-12-06 un task început nu se mai întorcea înaintea lui „În lucru” (grupul 32).
- O coloană proprie care are task-uri nu trece peste „În lucru”, pentru că task-urile ei ar ajunge de cealaltă parte fără estimarea sau motivul pe care le cere mutarea (grupul 23).
- Terminate sunt task-urile din „Gata”. Marcajul „coloană de task-uri terminate”, pe care ownerul îl putea pune pe orice coloană, dispare.

## Motiv
- Cu marcajul liber, orice coloană putea deveni „terminată”, deci rapoartele puteau fi umflate dintr-un click, fără urmă în istoric.
- Rapoartele și timpul lucrat au nevoie să știe sigur care coloană înseamnă „în lucru”, „pe pauză” și „gata”, în orice proiect.
- Motivul pauzei și estimarea se cer exact în clipa în care contează, la mutare.
- Planurile se schimbă: un task început sau terminat poate trebui lăsat pentru mai târziu. Motivul cerut la întoarcere lasă o urmă în istoric, ca la pauză, iar rapoartele rămân corecte, pentru că un task întors din „Gata” nu mai e numărat ca terminat (grupul 32).

## Alternative
- O singură coloană „terminată” la alegerea ownerului: rezolva doar umflarea rapoartelor, nu și timpul lucrat.
- Doar coloanele fixe, fără coloane proprii: mai simplu, dar echipele care au un pas de review n-ar mai avea unde să-l pună.
- Arhivatele rămase doar în lista proiectului: restaurarea ar fi rămas departe de board.
- Întoarcerea doar în Backlog: coloanele proprii dinaintea lui „În lucru”, ca „Analiză”, n-ar fi avut drum înapoi.
- Întoarcerea fără motiv: mai rapidă, dar fără nicio urmă a motivului pentru care un task început a fost lăsat.
- „În pauză” ca singurul loc pentru un task lăsat: unul amânat pe termen lung ar fi stat printre cele care așteaptă ceva anume, cu timpul lucrat la vedere.

## Legate
[[Kanban pe steroizi/_Architecture|_Architecture]] · [[Kanban pe steroizi/Decisions/Arhivare în loc de ștergere|Arhivare în loc de ștergere]] · [[Kanban pe steroizi/Decisions/Timp lucrat în programul de lucru|Timp lucrat în programul de lucru]]
