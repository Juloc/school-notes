# Das offene Format (Export, Version 1)

Alle Hefte (oder eines) als ZIP, lesbar ohne School Notes (PLAN-1.0 F2). Die Web-App erzeugt es (`GET /api/web/v1/export` und
`GET /api/web/v1/notebooks/{id}/export`), die iPad-App erzeugt dasselbe Muster aus den lokalen Daten.

## Aufbau

```
manifest.json                          format, version, welche Hefte
README.txt                             eine kurze Lesehilfe im ZIP selbst
notebooks/<name>/notebook.json         ein Heft: Seiten, Papier, Größe, Texte
notebooks/<name>/pages/0001.svg        eine Seite als Bild (SVG), in Seitenpunkten
notebooks/<name>/files/<id>.jpg|png|pdf   Scans, PDFs, Fotos, Vorlagen, Cover
```

`<id>` ist die id der Datei ohne Bindestriche (32 Zeichen, Kleinbuchstaben); beide Exporte (Web und iPad) benennen die Dateien so.

`<name>` besteht nur aus Kleinbuchstaben, Ziffern und Bindestrichen (Umlaute: ae, oe, ue, ss) und endet auf die ersten acht Zeichen der Heft-id.

## `manifest.json`

`format` ist `school-notes-export`, `version` ist `1`; dazu `app`, `exportedAt` und `notebooks`: je Heft `id`, `title`, `path`.

## `notebook.json`

`format`, `version`, `id`, `title`, `type` (`pages` oder `whiteboard`), `template` (Papier des Hefts), `pageSize` (`a4`, `a5`, `letter`, `screen`; fehlt: A4),
`landscape` (nur wenn quer), `createdAt`, `folder` (Namen der Ordner von außen nach innen), `cover` (Stil, Farben, Emoji, Datei; bei Stil `template` dazu `template`, eine der zwölf Vorlagen, und `title`, wie der Name darauf steht: `label`, `big`, `small`, `none`) und `pages`.

Jede Seite: `id`, `number`, `template` (nur wenn die Seite ihr eigenes Papier hat), `width`, `height` (Seitenpunkte; ein A4-Blatt ist 595 mal 842),
`heading`, `printedText`, `solution`, `additions`, `content` (`type`: `drawing`, `scan` oder `pdf`, dazu `file` und `pageIndex`), `paper` (eine Vorlage aus Bild
oder PDF), `svg` (Pfad der Seite).

## Die Seiten als SVG

Maße in Seitenpunkten (`viewBox="0 0 <width> <height>"`). Das gedruckte Papier und die Striche stehen als Pfade, Fotos und Sticker als Bilder mit
**relativen** Verweisen (`../files/<id>.<endung>`; jeder Verweis nennt eine Datei, die im ZIP liegt, ein Test prüft das), Aufnahmen und Verweise als Marken. Nichts verweist ins Netz.
Ein Scan oder ein Bild als Papier der Seite liegt als Bild unter allem anderen, über dem Papier. **Eine PDF-Seite wird nicht gezeichnet:** Ein Browser kann ein PDF nicht als `<image>` zeigen, die Seite im SVG hat also nur ihre Striche und Objekte; das PDF liegt in `files/` und `content.file` und `content.pageIndex` in `notebook.json` nennen die Seite.
Zeichen, die XML 1.0 nicht erlaubt (Steuerzeichen außer Zeilenumbruch und Tabulator, U+FFFE, U+FFFF, ein einzelnes Surrogat), stehen in keinem Text; ein Emoji (gültiges Surrogatpaar) bleibt.

**Gesperrte Hefte fehlen im Export.** Ein auf dem iPad gesperrtes Heft (Face ID, `locked`) liegt weder im Gesamtexport noch im Export des einen Hefts (dort ist die Antwort ein 404): Die Sperre heißt, dass das Heft nicht ohne den Besitzer am Gerät geöffnet wird (DECISIONS 36). Der iPad-Export aus den lokalen Daten ist davon nicht berührt.

## Grenzen des Downloads im Web

Eine Person lädt einen Export nach dem anderen (ein zweiter, solange einer läuft, antwortet 429); ein ZIP über 2 GB bricht mit einem Satz ab (413), dann Hefte einzeln laden.

## Was nicht dabei ist

Karteikarten, Noten, Stundenplan und der erkannte Text sind keine Hefte und stehen nicht im Export dieser Version. Die Freigaben, Geräte und Konten auch nicht.
