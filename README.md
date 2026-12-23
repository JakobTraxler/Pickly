<img src="docs/icon.png" width="96" alt="Pickly">

# Pickly

**RAW-Fotos in Rekordzeit aussortieren.** Bild ansehen, Taste drücken, das nächste ist sofort da.
Für alle, die nach einem Shooting vor hunderten RAW-Dateien sitzen und nur wissen wollen: passt oder raus?

![Sichten](docs/screenshots/sichten-dunkel.png)

## Download

Die neueste Version gibt es unter **[Releases](../../releases/latest)**: `Pickly-Setup-….exe` herunterladen und starten.
Läuft unter Windows 10 und 11 (64 Bit), Adminrechte sind nicht nötig.

Pickly sucht beim Start selbst nach Updates und installiert sie auf Wunsch mit einem Klick.
Abschalten kannst du das in den Einstellungen.

> **Erster Start:** Windows zeigt eventuell „Der Computer wurde durch Windows geschützt“, weil der Installer nicht signiert ist.
> Dann auf *Weitere Informationen → Trotzdem ausführen* klicken.

## So funktioniert es

1. **Ordner öffnen** und mit der Leertaste das **Sichten** starten.
2. **↑ Passt**, **↓ Raus**, **S Vielleicht**. Das nächste Bild erscheint sofort, Strg+Z holt das letzte zurück.
3. In der **Übersicht** filtern und zum Beispiel alle passenden Bilder in einen Unterordner verschieben oder an Lightroom übergeben.

![Übersicht](docs/screenshots/uebersicht-hell.png)

## Was Pickly kann

**Sichten**
- Großes Bild mit Timeline, das aktuelle Bild steht immer in der Mitte
- Grenzfälle auf „Vielleicht“ setzen und am Ende in einer kurzen zweiten Runde entscheiden
- Lupe bei 100 % in voller Auflösung, um die Schärfe zu beurteilen
- Serien nebeneinander vergleichen und mit einer Taste das beste behalten
- Aufnahmedaten mit Histogramm, Warnung für über- und unterbelichtete Stellen
- Vollbild, mehrfaches Rückgängig

![Serie vergleichen](docs/screenshots/serie.png)

**Direkt von der Speicherkarte**
- Karte einstecken, sichten, nur die guten Bilder auf den PC kopieren
- Jede Kopie wird geprüft, auf der Karte verändert Pickly nichts

**Übersicht**
- Filter nach Passt, Raus, Vielleicht und Unbewertet, Kachelgröße stufenlos einstellbar
- Mehrfachauswahl mit Strg und Umschalt, Doppelklick sichtet ab diesem Bild weiter
- Passende oder aussortierte Bilder in Unterordner verschieben oder in den Papierkorb legen
- Verschieben lässt sich mit Strg+Z zurücknehmen
- RAW+JPG zählt als ein Bild, zugehörige JPG-, XMP- und ACR-Dateien wandern mit

**Lightroom**
- Übergibt Bilder an das neue Lightroom, Classic oder ein Programm deiner Wahl
- Bewertungen als XMP speichern (Sterne und Farbmarkierung); vorhandene XMP-Dateien werden nur ergänzt

**Komfort**
- Ordnerbaum, Favoriten und zuletzt verwendete Ordner
- Heller und dunkler Modus, Akzentfarben, frei belegbare Tasten

| Hell | Nur „Passt“ |
|---|---|
| ![Sichten im hellen Modus](docs/screenshots/sichten-hell.png) | ![Gefilterte Übersicht](docs/screenshots/filter-passt.png) |

## Warum ist das so schnell?

Jede RAW-Datei enthält bereits ein fertiges Vorschau-JPEG. Pickly liest genau dieses Bild, statt die vollen Sensordaten zu entwickeln,
und lädt die nächsten Bilder schon im Voraus. Bei einer 85 MB großen Sony-Datei sind das nur etwa 0,3 MB, deshalb klappt es auch
direkt von der Speicherkarte. Erst wenn du mit Z auf 100 % gehst, entwickelt Pickly dieses eine Bild in voller Auflösung.

| Kamera | Format | Stand |
|---|---|---|
| Sony | ARW | schnell, im Alltag erprobt |
| Canon | CR2, CR3 | schnell, bisher nur mit nachgebauten Dateien getestet |
| Nikon | NEF | schnell, bisher nur mit nachgebauten Dateien getestet |
| Fujifilm | RAF | schnell, bisher nur mit nachgebauten Dateien getestet |
| Adobe | DNG | schnell, bisher nur mit nachgebauten Dateien getestet |
| Panasonic | RW2 | eingebaut, noch nicht getestet |
| Olympus, Pentax | ORF, PEF | funktioniert eventuell nur langsam (über LibRaw) |

Klappt es mit deiner Kamera nicht? Dann gern ein [Issue](../../issues) mit Kameramodell anlegen.

## Tasten

| Taste | Sichten | Übersicht |
|---|---|---|
| ↑ / ↓ | Passt / Raus | Auswahl bewegen |
| D / A oder P / X | Passt / Raus | Auswahl: Passt / Raus |
| S | Vielleicht | Auswahl: Vielleicht |
| ← → | Blättern | Auswahl bewegen |
| Strg+Z | Rückgängig, Bild kommt zurück | Rückgängig (auch Verschieben) |
| U oder Rücktaste | Bewertung löschen | Bewertung löschen |
| Z | halten: Lupe 100 %, tippen: Zoom an/aus | – |
| V | Serie vergleichen (Eingabe: das beste, Rest raus) | – |
| I | Aufnahmedaten ein/aus | Aufnahmedaten ein/aus |
| J | Belichtungswarnung | – |
| Leertaste | Zur Übersicht | Sichten starten |
| Entf | Raus | In den Papierkorb |
| F11 | Vollbild | Vollbild |

## Deine Daten

Alles bleibt auf deinem Rechner. Bewertungen und Einstellungen liegen in `%LocalAppData%\Pickly`, der Inhalt deiner RAW-Dateien
wird nie verändert. Ins Internet geht Pickly nur, um bei GitHub nach der neuesten Version zu fragen und ein Update zu laden.

**Fenster bleibt weiß?** Das liegt am Grafiktreiber. Pickly sollte das selbst erkennen. Falls nicht: Strg+Umschalt+R drücken
oder im Startmenü „Pickly (Kompatibilitätsmodus)“ starten.

## Selbst bauen

Voraussetzung ist das [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

- `build.bat` baut Pickly und startet es (`publish\Pickly.exe`)
- `build-installer.bat` erstellt den Installer, dafür braucht es zusätzlich [Inno Setup 6](https://jrsoftware.org/isdl.php)

**Neue Version veröffentlichen:** `<Version>` in `src/UltraFastRawCuller.App/UltraFastRawCuller.App.csproj` erhöhen, in
`CHANGELOG.md` einen Abschnitt ergänzen und auf `main` hochladen. GitHub baut den Installer und veröffentlicht ihn, alle
installierten Versionen melden dann das Update.

Die Bilder in den Screenshots sind künstlich erzeugt (`tools/demo_fotos.py`). Den Versionsverlauf findest du im [Changelog](CHANGELOG.md).
