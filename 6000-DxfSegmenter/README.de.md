# DXF Segmenter

**Lasergeschnittene Trassen für die Modellbahn – direkt aus dem WinTrack-Gleisplan.**

*English version: [README.md](README.md)*

Der DXF Segmenter liest einen als DXF exportierten Gleisplan aus
[WinTrack](https://www.wintrack.de), erkennt die Trassen (die Sperrholzbretter,
auf denen das Gleis in offener Rahmenbauweise liegt), zerlegt sie in Teile, die
in den Bauraum eines Lasercutters passen, verbindet benachbarte Teile mit
Schwalbenschwänzen und verteilt alles platzsparend auf möglichst wenige
Laserplatten („Kacheln“). Heraus kommen je Kachel eine DXF-Datei für den Laser
und ein Montageplan als DXF oder druckfertiges PDF.

## Herunterladen und starten (ohne Kompilieren)

Das fertige Programm steht auf der
[**Release-Seite**](https://github.com/CANguru-System/1000-CANguru-Aktuelle-Version/releases/tag/dxfsegmenter-v1.4.1) bereit:
[`DxfSegmenter.exe`](https://github.com/CANguru-System/1000-CANguru-Aktuelle-Version/releases/download/dxfsegmenter-v1.4.1/DxfSegmenter.exe)
(ca. 50 MB) herunterladen und per Doppelklick starten – keine Installation, keine .NET-Laufzeit nötig
(Windows 10/11, 64 Bit). Warnt Windows SmartScreen, weil die Datei nicht
signiert ist: „Weitere Informationen“ → „Trotzdem ausführen“.
Details in [`DXFSEGMENTER/LIESMICH.txt`](DXFSEGMENTER/LIESMICH.txt).

## Selbst kompilieren

Voraussetzungen: Windows 10/11 und das kostenlose
[.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/CANguru-System/1000-CANguru-Aktuelle-Version.git
cd 1000-CANguru-Aktuelle-Version/6000-DxfSegmenter
dotnet build
dotnet run
```

Alternativ `DxfSegmenter.slnx` in Visual Studio 2026 öffnen und F5 drücken.
Die benötigten Bibliotheken (Clipper2, IxMilia.Dxf) lädt `dotnet` beim ersten
Bauen automatisch von nuget.org; die beiliegende `nuget.config` legt diese
Quelle fest.

Dieselbe Programmdatei wie auf der Release-Seite (eine einzige `.exe`, ohne
.NET-Installation lauffähig) entsteht mit:

```powershell
dotnet publish DxfSegmenter.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o DXFSEGMENTER
```

Das Ergebnis liegt danach in `DXFSEGMENTER\DxfSegmenter.exe`.

## Bedienung

1. **Datei → DXF öffnen** (Strg+O): Der Plan wird angezeigt, die Trassen werden
   sofort erkannt (grüne Fläche).
2. **Segmentierung → Einstellungen**: Bauraum (Vorgabe 410 × 400 mm), Rand,
   Teileabstand, Trassenbreite usw. Die Werte werden gespeichert.
3. **Segmentierung → Segmentieren und anordnen** (F5).
4. Registerkarte **Kacheln**: Teile mit der Maus verschieben (auch auf eine
   andere oder die leere „Neue Kachel“), mit Strg+Mausrad drehen (5°,
   mit Umschalt 1°), R dreht um 90°. Rot umrandete Teile überlappen oder ragen
   aus dem Nutzbereich. F6 ordnet alles neu an.
5. **Datei → Kacheln als DXF exportieren** (Strg+E): je Kachel eine Datei
   `<Name>_KachelNN.dxf` mit den Layern `SCHNITT` (Konturen) und `GRAVUR`
   (Segmentnummern als Linien). Optional `KACHEL` (Rahmen, nicht schneiden).
6. **Datei → Montageplan als DXF exportieren**: alle Segmente mit Nummern an
   ihrer Einbaulage über dem Gleisplan. **Montageplan als PDF exportieren**
   (Strg+P) liefert dasselbe als druckfertige DIN-A4-Seite, unter jeder
   Segmentnummer die Kachel des Teils (z. B. „K3“).

In beiden Ansichten: Mausrad zoomt, mittlere Maustaste verschiebt, Doppelklick
passt die Zeichnung ins Fenster ein. **Ansicht → Lupe** (Strg+L) schaltet eine
runde Lupe ein, die dem Mauszeiger folgt – praktisch bei großen Plänen;
Umschalt+Mausrad ändert die Vergrößerung (1,5- bis 10-fach).
**Hilfe → Bedienung** (F1) öffnet eine Kurzanleitung mit allen Maus- und
Tastenbefehlen; das Fenster kann neben dem Programm geöffnet bleiben.

In der Lasersoftware dem Layer `SCHNITT` die Schneidparameter und dem Layer
`GRAVUR` eine schwache Linien- oder Gravureinstellung zuordnen. Vor der ganzen
Anlage einen Probeschnitt machen (zwei Teile mit einem Verbinder) und bei Bedarf
das Spiel des Verbinders anpassen.

## Beispielpläne

Im Ordner `TEST` liegen drei WinTrack-Pläne zum Ausprobieren sowie die damit
erzeugten Ergebnisse:

```
TEST/
  WinTrack_Export/      Beispielpläne (DXF) mit Vorschaubildern
  KachelnFuerDenLaser/  die erzeugten Kacheldateien für den Laser, je Plan
  Montageplaene/        die erzeugten Montagepläne (PDF)
```

Ergebnisse mit den Standardeinstellungen (Kachel 410 × 400 mm):

| Plan | Trassenteile | Verbinder | Kacheln |
|---|---|---|---|
| Nebenbahn mit Rampe (`Nebenbahn.dxf`) | 9 | 10 | 3 |
| Bahnhof mit Weichen und Kreuzung (`Bahnhof.dxf`) | 23 | 33 | 8 |
| Schattenbahnhof mit Rampe (`SBH.dxf`) | 22 | 44 | 9 |

Die Rechenzeit beträgt etwa eine Sekunde je Plan.

## Erwartete DXF-Struktur (WinTrack-Export)

| Farbe (ACI) | Bedeutung                                      |
|-------------|------------------------------------------------|
| 16          | Trassenränder (beide Seiten jeder Trasse)      |
| 250         | Gleise                                         |
| 230         | Höhenmarken (Text = Höhe in mm, „T“-Symbol)    |
| Linientyp DOT | verdeckte Abschnitte (werden normal verarbeitet) |

Die Farben sind in den Einstellungen änderbar.

## Verfahren

- **Trassenerkennung** (`Core/Trassen`): Randlinien werden zu Ketten verbunden,
  die Trassenbreite als häufigster Randabstand bestimmt und je Kette die Seite
  ermittelt, auf der die Trasse liegt. Weichen und Kreuzungen müssen nicht
  erkannt werden – die Bänder überlappen dort und werden vereinigt.
- **Höhen**: Höhenmarken werden der nächsten Gleismitte zugeordnet und über das
  Gleisnetz (inkl. Weichenanschlüssen) interpoliert. Überlappende Trassen
  werden nur bei passender Höhe vereinigt, damit Brücken und Rampen über
  anderen Gleisen eigene Teile bleiben. Verdächtige Überlappungen mit geringem
  Höhenunterschied werden als Hinweis gemeldet.
- **Lücken schließen**: Parallele Trassen mit kleinem Abstand (z. B. im
  Bahnhof) werden zu einem Brett zusammengefasst.
- **Segmentierung** (`Core/Segmentierung`): Schnitte quer zur Gleismitte,
  von den Enden her so lang wie möglich; keine Schnitte, die ein anderes Gleis
  schräg kreuzen, keine dünnen Stege. Kurze Reststücke werden zum Schluss mit
  einem Nachbarteil zusammengelegt, wenn das Ergebnis auf eine Kachel passt und
  kompakt bleibt.
- **Verbinder** (`Core/Segmentierung/Verbinder.cs`): An jeder Stoßstelle
  zweier Teile erhalten beide je eine halbe Schwalbenschwanz-Aussparung; ein
  symmetrisches Verbinderstück (in der Fuge schmal, an den Enden breit) wird
  separat gelasert und hält die Teile zusammen. Je Gleismitte, die die Fuge
  kreuzt, ein Verbinder; ringsum bleibt ein Mindeststeg stehen. Übereinander
  liegende Teile (andere Höhe) erhalten keinen Verbinder. Die Verbinderstücke
  werden mit auf die Kacheln verteilt und erscheinen im Montageplan auf dem
  Layer `VERBINDER` an ihrer Einbaustelle.
- **Anordnung** (`Core/Anordnung`): Rasterbasiertes Bottom-Left-Nesting mit
  Drehungen in 15°-Schritten und garantiertem Teileabstand.
- **Export** (`Core/Export`): Kacheldateien und Montageplan als DXF, der
  Montageplan zusätzlich als PDF (ohne fremde Bibliothek direkt geschrieben).

## Grenzen

- Zugeschnitten auf den DXF-Export von WinTrack; andere Programme funktionieren,
  wenn die Trassenränder als Linien einer eigenen Farbe vorliegen.
- Die Höhenauswertung ist nur so gut wie die Höhenmarken; eine Marke genau
  zwischen zwei Gleisen kann dem falschen zugeordnet werden.
- Die automatische Anordnung erreicht bei gebogenen Teilen meist 50–60 %
  Plattenausnutzung; von Hand lässt sich manchmal eine Platte einsparen.
- Geschnitten wird stets quer zum Gleis, nie längs zwischen zwei Gleisen. Ein
  Bahnhofsbrett aus vielen zusammengefassten Gleisen, das breiter ist als die
  Kachel, lässt sich daher nicht zerlegen; das Programm meldet es, und
  „Lücken zwischen Trassen schließen“ auszuschalten hilft.

## Sicherheit

Beim Lasern von Holz entstehen Rauch und Brandgefahr. Für eine gute Absaugung
sorgen, eine zur Wellenlänge passende Schutzbrille tragen und das Gerät nie
unbeaufsichtigt laufen lassen.

## Lizenz

Veröffentlicht unter der [MIT-Lizenz](LICENSE). Die verwendeten Bibliotheken
Clipper2 (Boost Software License 1.0) und IxMilia.Dxf (MIT) behalten ihre
eigenen Lizenzen.

---

© 2026 CANguru
