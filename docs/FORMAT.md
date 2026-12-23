# The format of a MatPaper library

A library is a folder – on this computer, a drive or a share of a NAS. Everything in it is readable without MatPaper: the documents are plain
files in folders with human readable names, their metadata lies beside each one as JSON, and MatPaper's own data sits in one hidden folder.
**There is no database on the share**: every computer keeps its own index (SQLite with full-text search) in its app data and rebuilds it from the
files at any time. Several computers can open the same library at the same time.

```
Familienablage/
├── Eingang/                                         new documents wait here until someone takes them over (a scanner may save here)
│   ├── Scan_20261205_0001.pdf
│   └── Scan_20261205_0001.pdf.matpaper.json         (once MatPaper read its text and made suggestions)
├── Stadtwerke Lindenau/2026/Rechnung/
│   ├── 2026-03-14 Stromabrechnung 2025.pdf          filed by the template of the library
│   └── 2026-03-14 Stromabrechnung 2025.pdf.matpaper.json
└── .thixpaper/
    ├── library.json                                 id, name, format version, created by
    ├── catalog.json                                 correspondents, document types, tags, projects
    ├── recipients.json                              for whom documents are: companies and persons (only once there is one)
    ├── number-ranges.json                          number ranges of the archive numbers (letters, name, digits)
    ├── searches/<id>.json                           saved searches
    ├── journal/<device>.jsonl                       what each computer changed, one line per change (each writes only its own file)
    ├── cache/<xx>/<sha256>.png                      thumbnails, by the content of the file (shared by every computer)
    ├── cache/<xx>/<sha256>.text.json                recognised text and number of pages (so no other computer reads a scan again)
    └── trash/<yyyy-MM-dd HHmmss>/<its path>         deleted documents with their metadata, until the trash is emptied
```

## The metadata file – MatPaper's format

`<file>.matpaper.json` is **exactly the sidecar MatPaper writes** (its `DocumentSidecar`, version 1). A MatPaper library is therefore a storage
location MatPaper can read (with "write metadata files" on), and a MatPaper storage location is a library MatPaper can open.

```json
{
  "version": 1,
  "token": "1b4e28ba-2fa1-11d2-883f-0016d3cca427",
  "title": "Stromabrechnung 2025",
  "documentDate": "2026-03-14T00:00:00",
  "documentType": "Rechnung",
  "correspondent": "Stadtwerke Lindenau",
  "recipient": "Muster GmbH",
  "tags": ["Haushalt", "Steuer"],
  "reviewed": true,
  "originalFileName": "Stromabrechnung 2025.pdf",
  "contentHash": "9f2c…",
  "archiveSerialNumber": 1,
  "archiveNumberPrefix": "ASN",
  "isEInvoice": false,
  "grossAmount": 1424.50,
  "currency": "EUR",
  "writtenUtc": "2026-12-05T13:32:00.000Z",
  "generator": "MatPaper 0.1.12-20261205"
}
```

- Correspondent, recipient, type, project and tags are **names**, never ids – the file means the same in any library and any MatPaper.
- `recipient` is for whom the document is (the correspondent is the other side); without the field it has none. A file in `Eingang/` may have one
  already, chosen with the scan on the phone: the suggestions from its text leave it as it is.
- `reviewed: false` – the document waits in the inbox. Taking it over sets `true` and files it by the template.
- `archiveSerialNumber` counts in the number range with the letters `archiveNumberPrefix`: ASN 1 and RE 1 are two papers. A file with a number and
  without letters (from before there were several ranges) means `ASN`.
- `contentHash` is the SHA-256 of the file (lowercase hex), MatPaper's duplicate check.
- Properties MatPaper does not know (a newer MatPaper's `sellerIban`, `buyerReference` …) are **kept** when MatPaper writes the file.
- A file is written atomically (a temporary file, then a move). A file without metadata (found by a scan) is shown in the inbox; MatPaper
  writes no metadata beside it until someone changes something.

## The template

Where a taken-over document goes, per library (MatPaper's tokens and German words for what is missing):

| Token | Value | Missing |
|---|---|---|
| `{Correspondent}` | the name | `Unsortiert` |
| `{Recipient}` | the name | `Ohne Empfänger` |
| `{Year}` `{Month}` `{Date}` | of the document's date (else the day it was added) | – |
| `{DocumentType}` | the name | `Ohne Typ` |
| `{Title}` | the title (else the original file name) | `Ohne Titel` |
| `{Ext}` | `.pdf` … (lowercase) | – |
| `{Asn}` | `ASN00017`, `RE00017` (the letters and digits of the number range) | empty |
| `{Id}` `{Token}` | the first 8 hex digits / the whole token | empty |

Default: `{Correspondent}/{Year}/{DocumentType}/{Date} {Title}{Ext}`. A taken name gets ` (2)`. A filed document that lies where the template put
it moves along when a value of the template changes (its correspondent, type, date, title …); one kept in a place of its own ("am Ort belassen") stays. Folders a move left
empty go (with what a system leaves in them: `.DS_Store`, `Thumbs.db`, `@eaDir` …); `Eingang/` always stays.

## catalog.json

```json
{
  "correspondents": [ { "name": "Telefonica Nord", "match": "Telefonica, TN-" } ],
  "documentTypes":  [ { "name": "Rechnung" } ],
  "tags":           [ { "name": "Steuer", "color": "#c0392b" } ],
  "projects":       [ { "name": "Renovierung 2026", "color": "#ef6c00", "notes": "Wohnzimmer und Flur" } ]
}
```

`match`: words of the text (comma separated) that point to a correspondent or type when a new document is analysed; empty: the name itself. A
name used by a document but missing here is listed all the same. A new library starts with MatPaper's document types. The last writer wins (the
file is small and changed rarely); a journal line tells the others to read it again.

## recipients.json

```json
{
  "version": 1,
  "recipients": [
    { "name": "Muster GmbH", "kind": "company", "otherNames": ["Muster"], "address": "Hafenweg 3\n12345 Lindenau", "notes": "seit 2020" },
    { "name": "Max Mustermann", "kind": "person" }
  ]
}
```

`kind` is `company` (also when it is missing) or `person`; empty fields are left out. A new document is recognised by the name, the other names and the
street with the number of the house; when two recipients fit alike none is suggested. Fields a program does not know (the VAT IDs, IBANs or presets a later
one may add) are **kept**. A name used by a document but missing here is listed all the same. Without the file and without such a name no page shows the
field. A file of its own for the same reason as the number ranges: an older program writes `catalog.json` whole and would drop it.

A saved search (`searches/<id>.json`) names one as `filter.recipient`, or has `filter.withoutRecipient: true` for the documents without one.

## number-ranges.json

```json
{
  "version": 1,
  "ranges": [ { "prefix": "ASN", "name": "", "digits": 5 }, { "prefix": "RE", "name": "Rechnungen", "digits": 5 } ]
}
```

The first range is the default one. `prefix`: 1 to 8 plain letters, compared without case. Without the file there is the one range `ASN`; letters
a document carries but the file does not list count as a range all the same. A file of its own because an older program writes `catalog.json` whole
and would drop it. Letters that documents use are not changed (they are on the labels). The last writer wins, as with the catalog.

## The journal

Each computer appends lines to `journal/<its device id>.jsonl` – never to another computer's file (a share has no locks one can trust):

```json
{"t":"2026-12-05T14:32:00+01:00","c":"Moved","p":"Telefonica Nord/2026/Rechnung/2026-12-05 Mobilfunk Dezember.pdf","f":"Eingang/Scan_20261205_0001.pdf","d":"ANNA-PC"}
```

Changes: `Document` (its metadata), `Added`, `Moved` (`f` = from), `Trashed`, `Restored`, `Catalog` (also the recipients and the number ranges), `Search`. The others read the lines they have
not read yet every few seconds and look at those files again; the files are the truth, the journal only says where to look. A full scan every
15 minutes finds what came without a line (a file copied in with Explorer). Files a scanner drops into `Eingang/` are picked up at every look.

## Format version

`library.json` carries `formatVersion` (now 1). A library of a newer format is opened read-only.
