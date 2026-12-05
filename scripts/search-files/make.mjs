// Makes the files of scripts/search-files, for trying the search in the tasks' files (docs/SPEC.md section 26.2):
// one of each kind the search reads, txt, md, pdf and docx, and a PDF with no text, as a scanned one, which it
// doesn't. Each goes in the folder of its task's key, where scripts/search-data.sh uploads it from. They were made
// once and are kept in git; running this again makes the very same bytes, so a change to a text shows in the diff.
//
// Usage: node scripts/search-files/make.mjs
//
// The PDFs are written by hand, with the standard Helvetica and its WinAnsi letters, so their text has no ă, ș or ț,
// as people sometimes write. The docx is the three parts Word needs, stored in a zip without compression.

import { mkdirSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { crc32 } from "node:zlib";

const here = dirname(fileURLToPath(import.meta.url));

function write(key, name, bytes) {
  mkdirSync(join(here, key), { recursive: true });
  writeFileSync(join(here, key, name), bytes);
  console.log(`${key}/${name}: ${bytes.length} bytes`);
}

// ---- txt

write(
  "INF-25",
  "procedura-de-restaurare.txt",
  Buffer.from(
    `Procedura de restaurare după un dezastru
Ultima revizie: octombrie 2026

1. Unde sunt copiile
Copiile de siguranță din afara firmei sunt păstrate în centrul de date al furnizorului din Frankfurt, într-un spațiu de stocare separat de contul nostru principal. O copie completă pleacă acolo în fiecare noapte, la ora 2.

2. Ordinea în care pornim serviciile
Întâi baza de date, apoi serverul de fișiere, apoi aplicația de facturare și abia la sfârșit magazinul online. Intranetul poate aștepta până a doua zi.

3. Cât durează
O restaurare completă, de la zero până la magazinul online pornit, durează cam 4 ore. Cel mai mult ține copierea bazei de date din Frankfurt, cam două ore și jumătate.

4. Cine decide
Decizia de a porni planul o ia directorul tehnic. Dacă nu poate fi găsit în 30 de minute, o ia colegul de gardă.
`,
    "utf8",
  ),
);

// ---- md

write(
  "SUP-4",
  "articole-planificate.md",
  Buffer.from(
    `# Articole planificate pentru baza de cunoștințe

## Comenzi

- Cum schimb adresa de livrare după ce am plasat comanda
- Cum anulez o comandă care n-a plecat încă

## Plăți

- Cum folosesc un card cadou: codul de pe spatele cardului se scrie în pasul de plată, la „Ai un card cadou?”. Ce rămâne pe card se poate folosi la o comandă viitoare, timp de 12 luni.
- De ce mi s-a blocat suma pe card de două ori

## Retururi

- În cât timp primesc banii înapoi după retur
- Ce fac dacă produsul a ajuns deteriorat
`,
    "utf8",
  ),
);

// ---- pdf

// A PDF of one page or more, its objects numbered from 1, with the offsets of the cross-reference table counted here.
function pdf(objects) {
  const parts = [Buffer.from("%PDF-1.4\n%\xe2\xe3\xcf\xd3\n", "latin1")];
  const offsets = [];
  let length = parts[0].length;
  objects.forEach((object, index) => {
    offsets.push(length);
    const head = Buffer.from(`${index + 1} 0 obj\n`, "latin1");
    const body = Buffer.isBuffer(object)
      ? object
      : Buffer.from(object, "latin1");
    const tail = Buffer.from("\nendobj\n", "latin1");
    parts.push(head, body, tail);
    length += head.length + body.length + tail.length;
  });
  const xref = [`xref\n0 ${objects.length + 1}\n`, "0000000000 65535 f \n"];
  for (const offset of offsets) {
    xref.push(`${String(offset).padStart(10, "0")} 00000 n \n`);
  }
  xref.push(
    `trailer\n<< /Size ${objects.length + 1} /Root 1 0 R >>\nstartxref\n${length}\n%%EOF\n`,
  );
  parts.push(Buffer.from(xref.join(""), "latin1"));
  return Buffer.concat(parts);
}

function stream(dictionary, content) {
  const bytes = Buffer.isBuffer(content)
    ? content
    : Buffer.from(content, "latin1");
  return Buffer.concat([
    Buffer.from(
      `<< ${dictionary} /Length ${bytes.length} >>\nstream\n`,
      "latin1",
    ),
    bytes,
    Buffer.from("\nendstream", "latin1"),
  ]);
}

const pdfText = (text) =>
  text.replace(/\\/g, "\\\\").replace(/\(/g, "\\(").replace(/\)/g, "\\)");

function textPdf(lines) {
  const content = ["BT", "/F1 11 Tf", "14 TL", "56 780 Td"];
  for (const line of lines) {
    content.push(`(${pdfText(line)}) Tj T*`);
  }
  content.push("ET");
  return pdf([
    "<< /Type /Catalog /Pages 2 0 R >>",
    "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
    "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
    "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
    stream("", content.join("\n")),
  ]);
}

write(
  "FAC-13",
  "format-export-saga.pdf",
  textPdf([
    "Formatul exportului pentru programul Saga",
    "",
    "Fisierul se trimite contabilei pana pe 5 ale lunii, pentru luna trecuta.",
    "",
    "- Tipul fisierului: CSV, cu separator punct si virgula.",
    "- Codificarea: Windows-1250, nu UTF-8, altfel Saga strica literele romanesti.",
    "- Coloanele, in ordine: numarul facturii, data, codul fiscal al clientului,",
    "  valoarea fara TVA, TVA si totalul.",
    "- Datele se scriu ca zz.ll.aaaa, iar sumele cu virgula zecimala.",
    "",
    "Exportul din noiembrie a fost refuzat de Saga pentru ca era in UTF-8.",
  ]),
);

// A page with only a picture on it, as a scanner makes: a grey square, and no text to read.
const pixels = Buffer.alloc(16 * 16, 0xa0);
write(
  "FAC-14",
  "factura-scanata.pdf",
  pdf([
    "<< /Type /Catalog /Pages 2 0 R >>",
    "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
    "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im1 4 0 R >> >> /Contents 5 0 R >>",
    stream(
      "/Type /XObject /Subtype /Image /Width 16 /Height 16 /ColorSpace /DeviceGray /BitsPerComponent 8",
      pixels,
    ),
    stream("", "q 480 0 0 680 56 100 cm /Im1 Do Q"),
  ]),
);

// ---- docx

// A zip of stored entries, with a fixed time, so the bytes come out the same on every run.
function zip(entries) {
  const locals = [];
  const centrals = [];
  let offset = 0;
  const time = 0; // 00:00:00
  const date = ((2026 - 1980) << 9) | (12 << 5) | 5; // 2026-12-05
  for (const [name, text] of entries) {
    const nameBytes = Buffer.from(name, "utf8");
    const data = Buffer.from(text, "utf8");
    const sum = crc32(data);
    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt16LE(20, 4);
    local.writeUInt16LE(0x0800, 6); // UTF-8 names
    local.writeUInt16LE(0, 8); // stored
    local.writeUInt16LE(time, 10);
    local.writeUInt16LE(date, 12);
    local.writeUInt32LE(sum, 14);
    local.writeUInt32LE(data.length, 18);
    local.writeUInt32LE(data.length, 22);
    local.writeUInt16LE(nameBytes.length, 26);
    local.writeUInt16LE(0, 28);
    locals.push(local, nameBytes, data);

    const central = Buffer.alloc(46);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt16LE(20, 4);
    central.writeUInt16LE(20, 6);
    central.writeUInt16LE(0x0800, 8);
    central.writeUInt16LE(0, 10);
    central.writeUInt16LE(time, 12);
    central.writeUInt16LE(date, 14);
    central.writeUInt32LE(sum, 16);
    central.writeUInt32LE(data.length, 20);
    central.writeUInt32LE(data.length, 24);
    central.writeUInt16LE(nameBytes.length, 28);
    central.writeUInt32LE(offset, 42);
    centrals.push(central, nameBytes);
    offset += local.length + nameBytes.length + data.length;
  }
  const directory = Buffer.concat(centrals);
  const end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50, 0);
  end.writeUInt16LE(entries.length, 8);
  end.writeUInt16LE(entries.length, 10);
  end.writeUInt32LE(directory.length, 12);
  end.writeUInt32LE(offset, 16);
  return Buffer.concat([...locals, directory, end]);
}

const xmlText = (text) =>
  text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");

function docx(paragraphs) {
  const body = paragraphs
    .map(([style, text]) =>
      style
        ? `<w:p><w:pPr><w:pStyle w:val="${style}"/></w:pPr><w:r><w:t xml:space="preserve">${xmlText(text)}</w:t></w:r></w:p>`
        : `<w:p><w:r><w:t xml:space="preserve">${xmlText(text)}</w:t></w:r></w:p>`,
    )
    .join("");
  return zip([
    [
      "[Content_Types].xml",
      '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>',
    ],
    [
      "_rels/.rels",
      '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>',
    ],
    [
      "word/document.xml",
      `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>${body}</w:body></w:document>`,
    ],
  ]);
}

write(
  "RU-25",
  "ghidul-angajatului.docx",
  docx([
    ["Title", "Ghidul angajatului"],
    ["Heading1", "Programul"],
    [
      null,
      "Lucrăm între 9 și 18, cu o oră de prânz luată când vrei, între 12 și 15. Vinerea se poate pleca la 16, dacă săptămâna e completă.",
    ],
    ["Heading1", "Concediul"],
    [
      null,
      "Cererea se face în intranet cu cel puțin două săptămâni înainte. Un concediu de peste 5 zile îl aprobă și directorul.",
    ],
    ["Heading1", "Parcarea"],
    [
      null,
      "Locurile de la subsol sunt doar pentru cei cu abonament. Cererea pentru un abonament se face la recepție, iar lista de așteptare e de cam trei luni.",
    ],
    ["Heading1", "Animalele de companie"],
    [
      null,
      "Câinii sunt bineveniți la birou vinerea, dacă sunt vaccinați și stau în zona de lângă bucătărie. În celelalte zile, doar cu acordul întregii echipe.",
    ],
    ["Heading1", "Echipamentele"],
    [
      null,
      "Laptopul și telefonul de serviciu se cer prin intranet. Un laptop pierdut se anunță în aceeași zi la Infrastructură.",
    ],
    ["Heading1", "Pe cine suni"],
    [
      null,
      "Pentru salarii, Resursele umane; pentru calculator, Infrastructura; pentru accesul în clădire, recepția.",
    ],
  ]),
);
