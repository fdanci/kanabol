# 0023. Modelul de chat prin Claude API

## Decizie
Modelul de chat e, momentan, Claude Opus 5.5 (`claude-opus-5-5`), chemat prin Claude API și plătit la consum. Aplicația îl cheamă doar prin interfața `IChatModel`, ca pe modelul de vectorizare. Vectorizarea rămâne pe Azure.

La modelul de chat pleacă întrebarea omului și titlurile și descrierile task-urilor întoarse de unelte. Acceptat pe 2026-11-30.

Chat-ul e oprit implicit. Oprit, aplicația pornește fără cheia lui.

## Motiv
- Alegerea e de început, făcută fără comparația de mână cu alți candidați. Se poate schimba cu o clasă nouă în Infrastructure, pentru că restul codului vede doar interfața.
- Modelul știe să cheme unelte. La proba de mână din 2026-11-27, cu o unealtă de căutare, a cerut două căutări deodată, cu texte scrise de el, apoi a răspuns doar din task-urile primite și le-a numit cheile.
- A răspuns în română corectă, cu diacritice, deși întrebarea și task-urile erau scrise fără.
- Prețul e 4 $ pe milionul de tokeni la intrare și 20 $ la ieșire. Proba a consumat 1701 tokeni la intrare și 454 la ieșire, adică aproximativ 0,016 $ pentru o întrebare.
- Modelul nu se retrage înainte de 2027-09-22, iar retragerea se anunță cu cel puțin 60 de zile înainte.

## Alternative
- Un model de chat din Azure: același furnizor ca vectorizarea, deci o singură cheie și o singură factură. Necomparat încă.
- Un model Claude mai mic: mai ieftin și mai rapid. Necomparat încă, deci nu se știe cât pierde la alegerea căutărilor și la română.
- Un model local: fără costuri și fără date trimise în afară, dar încă un serviciu de operat pe server. Rămâne comparația din pasul 6.

## Legate
[[Kanban pe steroizi/_Architecture|_Architecture]] · [[Kanban pe steroizi/RAG spec|RAG spec]] · [[Kanban pe steroizi/Decisions/Modele AI în spatele unei interfețe|Modele AI în spatele unei interfețe]] · [[Kanban pe steroizi/Decisions/Vectori în PostgreSQL prin pgvector|Vectori în PostgreSQL prin pgvector]]
