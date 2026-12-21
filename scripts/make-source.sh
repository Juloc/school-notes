#!/usr/bin/env bash
# Writes the source file that SideStore (and AltStore) read to offer the app and its updates.
# usage: make-source.sh <ipa> <version> <owner/repo> <out.json> [release tag, default latest; "dev-build" is the test build of the branch dev]
set -euo pipefail

ipa="$1" version="$2" repo="$3" out="$4" tag="${5:-latest}"
size="$(wc -c < "$ipa" | tr -d ' ')"
today="$(date -u +%Y-%m-%d)"
base="https://github.com/$repo/releases/download/$tag"
name="School Notes"
ident="app.junotes.source"
[ "$tag" = latest ] || { name="School Notes ($tag)"; ident="$ident.$tag"; }

cat > "$out" <<JSON
{
  "name": "$name",
  "identifier": "$ident",
  "subtitle": "Notizen für die Schule",
  "apps": [
    {
      "name": "School Notes",
      "bundleIdentifier": "app.junotes.ios",
      "developerName": "Juloc",
      "subtitle": "Hefte, Noten und Lernen auf dem iPad",
      "localizedDescription": "Handschriftliche Hefte mit dem Apple Pencil, Ordner und Fächer, Noten, Stundenplan, Karteikarten und Lernhilfen.",
      "version": "$version",
      "versionDate": "$today",
      "size": $size,
      "downloadURL": "$base/SchoolNotes.ipa",
      "versions": [
        {
          "version": "$version",
          "date": "$today",
          "size": $size,
          "downloadURL": "$base/SchoolNotes.ipa",
          "localizedDescription": "Neue Version aus der CI."
        }
      ]
    }
  ],
  "news": []
}
JSON
echo "$out"
