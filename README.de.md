# 6000-DxfSegmenter

*English version: [README.md](README.md)*

Zerlegt die Trassen (Sperrholz-Unterbau) eines WinTrack-Gleisplans in Teile,
die in den Bauraum eines Lasercutters passen, verteilt sie platzsparend auf
Kacheln und gibt je Kachel eine DXF-Datei zum Schneiden aus.

## Herunterladen und starten (ohne Kompilieren)

Das fertige Programm steht auf der
[**Release-Seite**](https://github.com/CANguru-System/6000-DxfSegmenter/releases/latest) bereit:
[`DxfSegmenter.exe`](https://github.com/CANguru-System/6000-DxfSegmenter/releases/latest/download/DxfSegmenter.exe)
(ca. 50 MB) herunterladen und per Doppelklick starten – keine Installation, keine .NET-Laufzeit nötig
(Windows 10/11, 64 Bit). Warnt Windows SmartScreen, weil die Datei nicht
signiert ist: „Weitere Informationen“ → „Trotzdem ausführen“.
Details in [`DXFSEGMENTER/LIESMICH.txt`](DXFSEGMENTER/LIESMICH.txt).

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
  schräg kreuzen, keine Kleinstreste und dünnen Stege.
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

## Lizenz

Veröffentlicht unter der [MIT-Lizenz](LICENSE). Die verwendeten Bibliotheken
Clipper2 (Boost Software License 1.0) und IxMilia.Dxf (MIT) behalten ihre
eigenen Lizenzen.
