# UWB-Plugin für DMXControl 3

GUI-Plugin für DMXControl 3.3, das Positionsdaten von **Makerfab MaUWB Direct** (DW3000) einliest, daraus die Position der Tags im Raum berechnet und diese an **Position-Master** übergibt. Zusätzlich berechnet es die Zielwinkel von Movingheads und zeigt alles in einer 2D- und 3D-Ansicht.

Ob ein Gerät Anker oder Tag ist, wird weiterhin mit der Software von Makerfab festgelegt. Das Plugin liest die `AT+RANGE`-Zeilen eines per USB angeschlossenen Ankers.

## Funktionen

- Einlesen der Messzeilen über die serielle Schnittstelle (115200 Baud), automatische Wiederverbindung, Statusanzeige.
- Trilateration (2D mit fester Tag-Höhe oder 3D), Ruhebereich gegen Messrauschen, weiche Nachführung mit einstellbarer Nachlaufzeit, Ausreißer-Filter.
- Anker-Positionen und Tags im Plugin einstellen; Anker ohne Daten werden rot markiert.
- Jeder Tag steuert einen **Position-Master** (Pan/Tilt), Raumbereich auf den vollen Pan/Tilt-Bereich abgebildet. Die Köpfe folgen über das normale Positionsmapping.
- Verhalten außerhalb des Raumbereichs wählbar (am Rand begrenzen oder letzte Position halten).
- **Lampen (3D):** X/Y/Z der Movingheads eintragen, Ausrichtung per zwei Referenzpunkten einlernen, Zielwinkel pro Lampe berechnen und in den automatisch angelegten Position-Master der Lampe schreiben.
- 2D- und 3D-Live-Ansicht, beide auch als andockbares DMXControl-Fenster. Die 3D-Ansicht zeigt zusätzlich die echte Pan/Tilt-Stellung eines Geräts und optional die unkalibrierte Darstellung nach Gradzahl.
- Simulationsmodus ohne Hardware.

## Stand

Die berechneten Winkel jeder Lampe werden in einen eigenen **Position-Master** geschrieben (Anzeigename `UWB <Lampenname>`; der interne Name "PositionMaster n" wird von DMXControl vergeben). Das Plugin legt ihn automatisch an und stellt Min/Max auf den Pan/Tilt-Bereich der Lampe. Den Master wendet man in DMXControl auf die Lampe an; Positionsmapping ist dafür nicht nötig.

Anlegen der Master, Setzen des Wertebereichs, Lampen-Einlernen und das Auslesen der Geräte-Stellung sind bisher **nicht an einem laufenden DMXControl mit echten Geräten geprüft**.

## Voraussetzungen

- Windows, Visual Studio oder .NET SDK mit Unterstützung für `net48`
- Ein gebautes DMXControl 3 (Debug), gegen das das Plugin kompiliert wird. Es ist x86.
- Standardmäßig wird das DMXControl-Repo in einem Nachbarordner erwartet (`..\lumos-git\Lumos\LumosGUI\bin\Debug`, relativ zum Wurzelordner dieses Repos). Mit der Umgebungsvariable `DMXC_BIN` oder `/p:DmxcBin=...` (Pfad mit abschließendem Backslash) lässt sich das ändern.

## Bauen und installieren

```
dotnet build UwbPlugin/UwbPlugin.csproj -c Debug
```

Der Build kopiert `UwbPlugin.dll` in den Ordner `Plugins` des DMXControl-Debug-Builds. DMXControl darf dabei nicht laufen, sonst ist die DLL gesperrt (es gibt dann nur eine Warnung). Danach DMXControl starten und das Plugin **"UWB Tracking (MaUWB)"** im Plugin-Manager aktivieren. Es erscheint das Menü **"UWB Tracking"**.

### In ein installiertes DMXControl

Das Skript `deploy.ps1` baut das Plugin gegen die installierte Version und kopiert es nach `<DMXControl>\GUI\Plugins\uwbplugin`. Die DMXControl-GUI muss beendet sein. Für das Kopieren fragt Windows nach Administratorrechten.

```
powershell -ExecutionPolicy Bypass -File .\deploy.ps1
```

Optionen: `-InstallDir` (falls DMXControl nicht gefunden wird), `-PluginDir` (anderer Zielordner), `-Configuration` (Standard `Release`).

## Benutzung

1. Fenster über das Menü öffnen, COM-Port wählen, Start drücken. Ohne Hardware: "Simulation" einschalten.
2. Tab **Einrichtung**: Anker (Position in Metern, Z = Montagehöhe), Tags mit Position-Master, Raumbereich und Tag-Höhe einstellen.
3. Tab **Einstellungen**: Einheit der Geräte (Standard cm), 2D/3D, Glättung, Verhalten außerhalb des Raums.
4. Tab **Lampen (3D)**: Lampen anlegen, Gerät zuordnen, Ausrichtung einlernen, "Master anlegen / abgleichen" drücken und den Master `UWB <Lampenname>` in DMXControl auf die Lampe anwenden.

Die Konfiguration liegt unter `%AppData%\DMXControl-UWB\uwb-config.xml`.

## Hinweise zur Messung

- Die Messwerte sind in Zentimetern, wenn der Gerätefilter ("Enable Filter") ausgeschaltet ist. Ein eingeschalteter Filter im Gerät glättet die Distanzen über Sekunden und macht die Ortung träge.
- Die Genauigkeit hängt stark von der Geometrie ab: Anker möglichst so verteilen, dass der Spielbereich innerhalb ihrer Fläche liegt. Ohne Sichtverbindung (Wände) werden die Distanzen länger gemessen.

## Tests

Der Rechenkern (Parser, Trilateration, Filter, Zielwinkel, Einlernen) ist ohne DMXControl testbar:

```
cd UwbPlugin.Tests
dotnet run
```

## Aufbau

- `UwbPlugin/Core` – Rechenkern ohne DMXControl-Abhängigkeit (Parser, Solver, Filter, Tracker, Zielwinkel, Konfiguration, serielle Quelle)
- `UwbPlugin` – Plugin, Service, WPF-Fenster, 2D-/3D-Ansicht
- `UwbPlugin.Tests` – Tests des Rechenkerns (Konsolenprogramm)
