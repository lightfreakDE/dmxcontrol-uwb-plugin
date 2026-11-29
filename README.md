# UWB-Plugin für DMXControl 3

GUI-Plugin für DMXControl 3.3, das Messdaten von **Makerfab MaUWB Direct** (DW3000) einliest, daraus die Position der Tags im Raum berechnet und damit **Movingheads** nachführt: Es berechnet für jede Lampe die Zielwinkel und schreibt sie in einen eigenen Position-Master. Positionsmapping oder ein zusätzliches HAL-Gerät sind dafür nicht nötig.

Ob ein Gerät Anker oder Tag ist, wird weiterhin mit der Software von Makerfab festgelegt. Das Plugin liest die `AT+RANGE`-Zeilen eines per USB angeschlossenen Ankers. Entwickelt mit Firmware `v01_01_006`, Hardware `v01_03_000`.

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
- Einlernen der Ausrichtung über zwei Referenzpunkte.
- Ein Position-Master pro Lampe, auf Wunsch automatisch angelegt, mit passendem Min/Max.
- 3D-Ansicht mit Soll-Strahl, Ist-Strahl (aktuelle Pan/Tilt-Stellung des Geräts) und optional der unkalibrierten Darstellung nach Gradzahl.

**Bedienung in DMXControl**

- Konfigurationsfenster im Stil des gewählten Themes (hell/dunkel).
- Live-Ansicht (2D) und 3D-Ansicht als andockbare Fenster.
- Offsets pro Tag (seitlich X/Y, Höhe, Nachlaufzeit) über ein Makro, das sich auf einen Executor legen lässt.

## Stand

Ortung, Konfigurationsfenster und andockbare Live-Ansicht laufen in einem Debug-Build von DMXControl mit echter Hardware.

Noch **nicht bestätigt**:

- Einlernen der Lampen, die Übertragung der Winkel auf echte Movingheads und der Ist-Strahl aus den Gerätewerten.
- Anzeigename der automatisch angelegten Master und das Zurücksetzen der Offsets beim Abschalten des Makros (korrigiert, aber noch nicht in DMXControl nachgeprüft).
- 3D-Berechnung mit echter Hardware.
- Betrieb in einem installierten (nicht selbst gebauten) DMXControl.

Offener Punkt: Die Executor-Fader des Offset-Makros können beim Ziehen ruckeln. Eine Ursache im Plugin ist behoben; ob das genügt oder ob die Executor-Anzeige von DMXControl selbst beteiligt ist, ist noch zu klären.

## Voraussetzungen

- Windows, Visual Studio oder .NET SDK mit Unterstützung für `net48`
- DMXControl 3, gegen dessen Assemblies das Plugin kompiliert wird (x86)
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

### Aktivieren

DMXControl starten und das Plugin **"UWB Tracking (MaUWB)"** im Plugin-Manager aktivieren. Es erscheint das Menü **"UWB Tracking"** mit

- UWB Tracking Konfiguration...
- UWB Live-Ansicht (andockbar)
- UWB 3D-Ansicht (andockbar)

DMXControl speichert den Aktiv-Status von GUI-Plugins erst beim vollständigen Beenden. Damit das Plugin auch nach einem unsauberen Ende aktiv bleibt, trägt es seinen Status zusätzlich selbst in die `GUIPluginConfig.xml` von DMXControl ein.

## Benutzung

### 1. Verbinden

Im Konfigurationsfenster den COM-Port wählen und **Start** drücken. Ohne Hardware: "Simulation (ohne Hardware)" einschalten. "DTR setzen" wird bei Boards mit nativem USB benötigt. Mit "Autostart" beginnt das Tracking beim Start von DMXControl. **Speichern** sichert die Konfiguration.

Beim Verbinden sendet das Plugin `AT+SETRPT=1`, damit der Anker Messwerte ausgibt (änderbar im Tab **Rohdaten**).

### 2. Einrichtung

- **Anker:** ID wie in der Makerfab-Software, Position in Metern, Z = Montagehöhe. Die Spalte "Messung" zeigt die aktuelle Distanz.
- **Tags:** ID und "Aktiv". Position, Aktualisierungsrate, Rechenfehler und Hinweise stehen in derselben Tabelle.
- **Raumbereich:** der Bereich, in dem sich die Darsteller bewegen.
- **Tag-Höhe:** Höhe des Tags über dem Boden (für die 2D-Berechnung).

Im Tab **Einstellungen** liegen Einheit der Geräte (Standard cm), 2D/3D, Verhalten außerhalb des Raums, die Offset-Bereiche und die Glättung.

### 3. Lampen

Im Tab **Lampen (3D)**:

1. Lampe anlegen: Name, Position der Lampen-Achse, Tag, "Stehend" falls sie nicht hängt. Die **Zielhöhe** gibt an, auf welche Höhe die Lampen im 2D-Betrieb zielen (z. B. Brusthöhe).
2. Optional das **Gerät in DMXControl** zuordnen. Daraus liest das Plugin den Pan/Tilt-Bereich und die aktuelle Stellung. Sonst die Bereiche in Grad von Hand eintragen.
3. **Einlernen:** Die Lampe im Programmer nacheinander auf zwei bekannte Punkte richten und jeweils X/Y/Z sowie die angezeigten Pan/Tilt-Werte eintragen. "Tag-Position übernehmen" füllt X/Y/Z aus dem Standort des Tags, der dafür an die beleuchtete Stelle gehalten wird. Danach **Einlernen (aus beiden Punkten)** drücken.
4. **Master anlegen / abgleichen** drücken und den Master `UWB <Lampenname>` in DMXControl auf die Lampe anwenden. Darüber wird das Tracking aktiviert und deaktiviert.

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
| `RangeParser.cs` | Auswertung der `AT+RANGE`-Zeilen |
| `Solver.cs` | Trilateration |
| `TagFilter.cs` | Ruhebereich, Ausreißer, weiche Nachführung |
| `UwbTracker.cs` | Zustand je Tag, Diagnose, Raumbereich |
| `Aiming.cs` | Lampenmodell, Zielwinkel, Einlernen |
| `MasterRange.cs` | Umrechnung von Grad in Master-Werte |
| `TagOffset.cs` | Offsets je Tag |
| `UwbConfig.cs` | Konfiguration |
| `Sources.cs` | serielle Quelle und Simulation |

`UwbPlugin` – Anbindung an DMXControl

| Datei | Inhalt |
|---|---|
| `UwbGuiPlugin.cs` | Plugin und Menü |
| `GuiPluginConfigHelper.cs` | Aktiv-Status des Plugins |
| `UwbService.cs` | Tracking und Ausgabeschleife |
| `HeadMasterOutput.cs` | Position-Master je Lampe |
| `TagOffsetMacros.cs` | Offset-Makros |
| `UwbWindow.xaml` | Konfigurationsfenster |
| `UwbLiveControl.xaml`, `Uwb3DControl.xaml` | 2D- und 3D-Ansicht |
| `UwbLiveWindow.cs`, `Uwb3DWindow.cs` | andockbare Fenster |

`UwbPlugin.Tests` – Tests des Rechenkerns (Konsolenprogramm)
