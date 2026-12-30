# UWB-Plugin für DMXControl 3

GUI-Plugin für DMXControl 3.3, das Messdaten von **Makerfab MaUWB Direct** (DW3000) einliest, daraus die Position der Tags im Raum berechnet und damit **Movingheads** nachführt: Es berechnet für jede Lampe die Zielwinkel und schreibt sie in einen eigenen Position-Master. Positionsmapping oder ein zusätzliches HAL-Gerät sind dafür nicht nötig.

Ob ein Gerät Anker oder Tag ist, lässt sich im Tab "Gerät" einstellen; geflasht wird weiterhin mit den Werkzeugen von Makerfab. Das Plugin liest die `AT+RANGE`-Zeilen eines per USB angeschlossenen Ankers. Entwickelt mit Firmware `v01_01_006`, Hardware `v01_03_000`.

## Funktionen

**Ortung**

- Einlesen über die serielle Schnittstelle (115200 Baud), automatische Wiederverbindung, Verbindungsanzeige, Rohdaten-Ansicht mit Befehlseingabe.
- Trilateration in 2D (mit fester Tag-Höhe) oder 3D (ab 4 Ankern).
- Ruhebereich gegen Messrauschen, weiche Nachführung mit einstellbarer Nachlaufzeit, Ausreißer-Filter.
- Anker ohne Daten werden nach 2 Sekunden in Tabelle und Ansichten rot markiert.
- Tag außerhalb des Raumbereichs: Die Lampen zielen auf den Rand (Standard) oder bleiben auf der letzten Position innerhalb.
- Bleiben die Daten eines Tags länger als 1,5 Sekunden aus, werden für ihn keine neuen Werte gesendet.
- Simulationsmodus ohne Hardware.

**Lampen**

- Position der Movingheads in X/Y/Z, Zuordnung zu einem Tag, hängend oder stehend.
- Einlernen der Ausrichtung über mehrere Referenzpunkte (Ausgleichsrechnung, Fehler je Punkt).
- Zoom über einen Parameter-Master: Je weiter das Ziel, desto enger der Zoom, damit der Lichtfleck gleich groß bleibt.
- Ein Position-Master pro Lampe, auf Wunsch automatisch angelegt, mit passendem Min/Max.
- 3D-Ansicht mit Soll-Strahl, Ist-Strahl (aktuelle Pan/Tilt-Stellung des Geräts) und optional der unkalibrierten Darstellung nach Gradzahl.

**Bedienung in DMXControl**

- Konfigurationsfenster im Stil des gewählten Themes (hell/dunkel).
- Live-Ansicht (2D, mit Meterraster, Lampen und Zielpunkten) und 3D-Ansicht als andockbare Fenster.
- Offsets pro Tag (seitlich X/Y, Höhe, Nachlaufzeit) über ein Makro, das sich auf einen Executor legen lässt.

## Stand

Version 0.1.0 lief in DMXControl mit echter Hardware: Eine Lampe hat drei Tags einschließlich der Umschaltung gut verfolgt.

Noch **nicht bestätigt**:

- Zoom-Master (Wirkung auf die Lampe), Einlernen mit 4 und mehr Punkten (Winkelfaktoren, Neigung der Aufhängung) und der Ist-Strahl aus den Gerätewerten.
- Das Zurücksetzen der Offsets beim Abschalten des Makros.
- 3D-Berechnung mit echter Hardware.

Offener Punkt: Die Executor-Fader des Offset-Makros ruckelten beim Ziehen. Die Werte werden jetzt über die Ereignisse der Makros gelesen statt abgefragt; ob die Fader damit ruhig laufen, ist in DMXControl zu prüfen.

## Gerät als Tag oder Anker konfigurieren

Im Tab **Gerät** den COM-Port des per USB angeschlossenen Moduls wählen und **Auslesen**. Rolle (Tag oder Anker) und Nummer einstellen und **Schreiben und speichern** drücken: Das Plugin schickt `AT+SETCFG` (und bei Änderung `AT+SETCAP`), `AT+SAVE` und `AT+RESTART` und liest die Werte zur Kontrolle zurück. Datenrate, Filter und Kapazität müssen auf allen Geräten gleich sein. Läuft auf dem Board ein eigenes Programm, das die Einstellungen beim Start setzt oder keine AT-Befehle durchreicht, muss es neu geflasht werden. Die Befehle folgen dem AT-Handbuch V1.1.1; mit echter Hardware ist diese Funktion noch nicht geprüft.

## Voraussetzungen

- Windows, Visual Studio oder .NET SDK mit Unterstützung für `net48`
- DMXControl 3.3.2 oder neuer, gegen dessen Assemblies das Plugin kompiliert wird (AnyCPU, läuft in der 32- und der 64-Bit-GUI)
- Für den normalen Build ein gebautes DMXControl (Debug) in einem Nachbarordner: `..\lumos-git\Lumos\LumosGUI\bin\Debug`, relativ zum Wurzelordner dieses Repos. Mit der Umgebungsvariable `DMXC_BIN` oder `/p:DmxcBin=...` (Pfad mit abschließendem Backslash) lässt sich das ändern.

## Bauen und installieren

### In den Debug-Build

```
dotnet build UwbPlugin/UwbPlugin.csproj -c Debug
```

Der Build kopiert `UwbPlugin.dll` in den Ordner `Plugins` des DMXControl-Debug-Builds. DMXControl darf dabei nicht laufen, sonst ist die DLL gesperrt (es gibt dann nur eine Warnung). Mit `/p:DmxcCopy=false` wird nicht kopiert.

### In ein installiertes DMXControl

`deploy.ps1` baut das Plugin gegen die installierte Version und kopiert es nach `<DMXControl>\GUI\Plugins\uwbplugin`. Die DMXControl-GUI muss beendet sein. Für das Kopieren fragt Windows nach Administratorrechten.

```
powershell -ExecutionPolicy Bypass -File .\deploy.ps1
```

Optionen: `-InstallDir` (falls DMXControl nicht gefunden wird), `-PluginDir` (anderer Zielordner), `-Configuration` (Standard `Release`).

### Automatischer Build auf GitHub

Der Workflow [`.github/workflows/build.yml`](.github/workflows/build.yml) führt bei jedem Push auf `main`, bei Pull Requests und auf Knopfdruck die Tests aus und baut das Plugin. Dafür lädt er die [Plugin-Bibliotheken von DMXControl](https://www.dmxcontrol.de/files/DMXControl_3/plugin-lib/dmxc-plugin-lib-3.3.0.zip) herunter (Version in `DMXC_LIB_VERSION`). Das Ergebnis (`UwbPlugin.dll`) liegt beim Lauf unter **Actions** als Artefakt zum Herunterladen.

**Der automatische Build prüft, ob das Plugin sich bauen lässt. Zum Benutzen `deploy.ps1` verwenden**, das passend zur eigenen Version baut. Das Artefakt ist gegen die Bibliotheken von DMXControl 3.3.0 gebaut (neuere sind nicht veröffentlicht):

- Zum Laufen braucht es mindestens 3.3.2, weil DMXControl erst ab dieser Version `CommunityToolkit.Mvvm` mitliefert.
- Es verweist auf `Google.Protobuf` 3.28, DMXControl 3.3.4 enthält 3.35. In einer solchen Version werden die Offset-Makros damit voraussichtlich nicht funktionieren.
- Es ist in DMXControl nicht erprobt.

### Aktivieren

DMXControl starten und das Plugin **"UWB Tracking (MaUWB)"** im Plugin-Manager aktivieren. Es erscheint das Menü **"UWB Tracking"** mit

- UWB Tracking Konfiguration...
- UWB Live-Ansicht (andockbar)
- UWB 3D-Ansicht (andockbar)

DMXControl speichert den Aktiv-Status von GUI-Plugins erst beim vollständigen Beenden. Damit das Plugin auch nach einem unsauberen Ende aktiv bleibt, trägt es seinen Status zusätzlich selbst in die `GUIPluginConfig.xml` von DMXControl ein.

## Benutzung

### 1. Verbinden

Im Konfigurationsfenster oben den COM-Port wählen und **Start** drücken. Ohne Hardware: "Simulation" einschalten. **Speichern** sichert die Konfiguration (das geschieht auch beim Schließen des Fensters).

Im Tab **Einstellungen** unter "Verbindung" liegen Baudrate, Startbefehl, "DTR setzen" (für Boards mit nativem USB) und "Autostart" (Tracking beim Start von DMXControl). Beim Verbinden sendet das Plugin `AT+SETRPT=1`, damit der Anker Messwerte ausgibt.

### 2. Einrichtung

- **Anker:** ID wie in der Makerfab-Software, Position in Metern, Z = Montagehöhe. Die Spalte "Messung" zeigt die aktuelle Distanz.
- **Tags:** ID und "Aktiv". Position, Aktualisierungsrate, Rechenfehler und Status (Hinweise oder aktive Offsets) stehen in derselben Tabelle.
- **Raumbereich:** der Bereich, in dem sich die Darsteller bewegen.
- **Tag-Höhe:** Höhe des Tags über dem Boden (für die 2D-Berechnung).

Im Tab **Einstellungen** liegen Einheit der Geräte (Standard cm), 2D/3D, Verhalten außerhalb des Raums, die Offset-Bereiche und die Glättung.

### 3. Lampen

Im Tab **Lampen (3D)**:

1. Lampe anlegen: Name, Position der Lampen-Achse, Tag, "Stehend" falls sie nicht hängt. Die **Zielhöhe** gibt an, auf welche Höhe die Lampen im 2D-Betrieb zielen (z. B. Brusthöhe).
2. Optional das **Gerät in DMXControl** zuordnen. Daraus liest das Plugin den Pan/Tilt-Bereich und die aktuelle Stellung. Sonst die Bereiche in Grad von Hand eintragen.
3. **Einlernen:** Die Lampe im Programmer auf eine Stelle richten, an der der Tag liegt (in Zielhöhe), und **Punkt aufnehmen** drücken: Das übernimmt X/Y/Z vom Tag und Pan/Tilt vom Gerät. Mindestens 2 Punkte, besser 5 oder mehr, weit verteilt (nah und fern, links und rechts). Punkte lassen sich in der Tabelle von Hand ändern oder löschen. **Einlernen** rechnet per Ausgleichsrechnung Vorzeichen, Pan-Null und Tilt-Offset; ab 4 Punkten kommen die Winkelfaktoren dazu (falls die Gradangabe des Geräts nicht stimmt), ab 5 die Neigung der Aufhängung. Der Fehler je Punkt und ein Hinweis, was noch fehlt, stehen darunter. Das Ergebnis ist unter "Ergebnis" von Hand korrigierbar. Ergibt sich ein Tilt-Offset von mehr als 6° gegenüber der Bereichsmitte, wird stattdessen schon ab 3 Punkten der Tilt-Faktor bestimmt (der Bereich in der Gerätebeschreibung stimmt dann meist nicht). Beim Zielen bleibt die Lampe auf der Tilt-Seite, auf der eingelernt wurde.
4. **Master anlegen / abgleichen** drücken und den Master `UWB <Lampenname>` in DMXControl auf die Lampe anwenden. Darüber wird das Tracking aktiviert und deaktiviert.

**Offset des Geräts:** DMXControl addiert den "Offset Pan" und "Offset Tilt" des Geräts zum Pan/Tilt-Wert, und der Bereich des Geräts gilt für diese Summe. Das Plugin liest den Offset vom zugeordneten Gerät (ohne Gerät trägst du ihn von Hand ein) und rechnet intern mit den echten Winkeln: Die Werte im Master sind der echte Winkel minus Offset, der Master-Bereich ist der Gerätebereich minus Offset. Wird der Offset nach dem Einlernen in DMXControl geändert, ist kein neues Einlernen nötig. Eine Lampe, die mit einem Offset ungleich 0 eingelernt wurde, vor dieser Änderung aber, muss einmal neu eingelernt werden.

**Tag per Eingangszuweisung wechseln:** Das Plugin meldet in der Eingangszuweisung von DMXControl den Node-Typ "UWB Kopf" (Kategorie "UWB") an. Jede aktive Lampe ist ein Element dieses Typs: Im Node wählst du die Lampe. Der Eingang "Tag" wählt die Tag-ID (ganze Zahl von 0 bis 63; -1 heißt "kein Tag"), verdrahte darauf eine Quelle, zum Beispiel einen Executor-Fader, eine Taste oder einen Master, den eine Cuelist setzt. Der Ausgang "Aktiver Tag" nennt den Tag, dem die Lampe gerade folgt (-1 = keiner). Bis der erste Wert ankommt, gilt der "Standard-Tag" aus der Lampenliste; die Spalte "Folgt Tag" zeigt live, welchen Tag die Lampe verfolgt. Das Einlernen per "Punkt aufnehmen" nutzt den gerade gewählten Tag. Jede Lampe hat einen festen Schlüssel in der Konfiguration; beim Umbenennen ändert sich nur der Name des Elements, die Verdrahtung bleibt. Der Node braucht eine DMXControl-Version mit Plugin-Node-Typen (3.4); in älteren Versionen gab es dafür einen einzelnen Eingang pro Lampe. Projekte mit diesen alten Eingängen ("UWB Tag <Lampe>") wandelt DMXControl beim Laden in den Node um, sobald das Plugin läuft. Noch nicht in DMXControl geprüft.

**Zoom nach Entfernung:** Bei der Lampe "Zoom folgt der Entfernung" aktivieren und den gewünschten Lichtfleck (Durchmesser in m) und den Zoomwinkel-Bereich der Lampe angeben (wird vom Gerät übernommen, sofern zugeordnet). Das Plugin legt den Parameter-Master `UWB Zoom <Lampenname>` an und schreibt den Winkel hinein, der den Lichtfleck konstant hält (Winkel = 2·atan(Durchmesser/2/Entfernung)). Diesen Master in DMXControl auf den Zoom der Lampe anwenden. Ist der Fleck mit dem Zoombereich nicht zu halten, bleibt der Zoom am Anschlag. Dieser Teil ist nur mit dem Rechenkern getestet, nicht in DMXControl.

Gesendet wird, wenn "Berechnete Winkel an die Lampen-Master senden" gesetzt ist und bei der Lampe "Ausgabe" aktiv ist. Intern heißt der Master weiterhin "PositionMaster n", `UWB <Lampenname>` ist sein Anzeigename. Min/Max stellt das Plugin nur bei eigenen Mastern ein; von Hand zugewiesene fremde Master behalten ihren Wertebereich.

### 4. Offsets über Executoren

1. In der Tag-Tabelle den Haken **Offset-Makro** setzen. Das Plugin legt das Makro `UWB T<Nummer> Offset` an.
2. Das Makro wie eine Cuelist auf einen Executor legen. Eine Verdrahtung ist nicht nötig.

| Bedienelement | Wirkung | Bereich (Standard) |
|---|---|---|
| Fader 1 | Zielpunkt in X verschieben | ± 2 m |
| Fader 2 | Zielpunkt in Y verschieben | ± 2 m |
| Fader 3 | Zielhöhe ändern | ± 1 m |
| Fader 4 | Nachlaufzeit ändern | ± 1 s |
| Taste 1 | alle Offsets zurücksetzen | |

Die Fadermitte entspricht 0. Die Bereiche sind im Tab **Einstellungen** änderbar. Die Offsets wirken auf alle Lampen, die dem Tag folgen; in der Live-Ansicht zeigt ein Kreuz den verschobenen Zielpunkt. Wird der Haken entfernt, gehen die Offsets auf 0 und die Makro-Fader in die Mitte.

### Speicherorte und Grenzen

- Die Konfiguration des Plugins liegt pro Rechner unter `%AppData%\DMXControl-UWB\uwb-config.xml`.
- Position-Master und Offset-Makros gehören zum DMXControl-Projekt. Das Plugin löscht sie nicht.
- Die Berechnung läuft in der DMXControl-GUI: Sie muss laufen, und der Anker muss an diesem Rechner angeschlossen sein.

## Hinweise zur Messung

- Den Gerätefilter ("Enable Filter") auf allen Geräten ausschalten. Er glättet die Distanzen über Sekunden und macht die Ortung träge.
- Die Genauigkeit hängt stark von der Geometrie ab: Anker möglichst so verteilen, dass der Spielbereich innerhalb ihrer Fläche liegt. Außerhalb wird die Messung ungenauer.
- Ohne Sichtverbindung (z. B. durch Wände) werden die Distanzen länger gemessen.

## Tests

Der Rechenkern (Parser, Trilateration, Filter, Raumbereich, Zielwinkel, Einlernen, Wertebereich der Master, Offsets) ist ohne DMXControl testbar. Dafür ist das .NET-8-SDK nötig.

```
cd UwbPlugin.Tests
dotnet run
```

## Aufbau

`UwbPlugin/Core` – Rechenkern ohne DMXControl-Abhängigkeit

| Datei | Inhalt |
|---|---|
| `Geometry.cs` | Punkt und Raumrechteck |
| `RangeParser.cs` | Auswertung der `AT+RANGE`-Zeilen |
| `Solver.cs` | Trilateration |
| `TagFilter.cs` | Ruhebereich, Ausreißer, weiche Nachführung |
| `UwbTracker.cs` | Zustand je Tag und Diagnose |
| `TagMotion.cs` | Ausgabestufe: Nachlauf, Offsets, Raumbereich |
| `Aiming.cs` | Lampenmodell, Zielwinkel |
| `Calibration.cs` | Einlernen aus mehreren Punkten |
| `SpotZoom.cs` | Zoomwinkel nach Entfernung |
| `MasterRange.cs` | Umrechnung von Grad in Master-Werte |
| `TagOffset.cs` | Offsets je Tag |
| `UwbConfig.cs` | Konfiguration |
| `LineSource.cs`, `SerialLineSource.cs`, `SimulatorLineSource.cs` | Datenquellen |

`UwbPlugin` – Plugin (`UwbGuiPlugin.cs`: Plugin und Menü, `UwbService.cs`: Tracking und Ausgabeschleife)

`UwbPlugin/Dmxc` – Anbindung an DMXControl

| Datei | Inhalt |
|---|---|
| `HeadMasterOutput.cs` | Position-Master je Lampe |
| `HeadZoomOutput.cs` | Zoom-Master je Lampe |
| `TagOffsetMacros.cs` | Offset-Makros |
| `DevicePositions.cs` | Geräte und ihre aktuelle Pan/Tilt-Stellung |
| `DmxcTools.cs` | gemeinsame Hilfen für Master und Fassaden |
| `GuiPluginConfigHelper.cs` | Aktiv-Status des Plugins |

`UwbPlugin/Ui` – Oberfläche (WPF, MVVM)

| Ordner / Datei | Inhalt |
|---|---|
| `UwbWindow.xaml` | Konfigurationsfenster mit Verbindungsleiste |
| `Views` | die vier Tabs |
| `ViewModels` | Logik der Tabs (`BasePropertyNotification` aus DMXControl, Befehle aus CommunityToolkit.Mvvm) |
| `Controls` | 2D- und 3D-Ansicht |
| `DockWindows.cs` | andockbare Fenster |
| `UwbStyles.xaml`, `UiTools.cs`, `Dialogs.cs` | Stile auf Basis des DMXControl-Themes, Farben, Zahleneingabe, Rückfragen |

`UwbPlugin.Tests` – Tests des Rechenkerns (Konsolenprogramm)
