# GlassDesk (Beta)

**Windows 11 im Mac-Look.** GlassDesk legt eine Menüleiste, ein Dock, einen eigenen Dateimanager, eine Suche, ein Kontrollzentrum, Widgets und eine kleine Insel oben am Bildschirm über dein Windows – alles im Glas-Stil von macOS.

> **English version below.**

---

## Bevor du anfängst

**Das hier ist eine Beta.** GlassDesk läuft bei mir jeden Tag, aber es ist kein fertiges Produkt. Rechne mit Fehlern, kleinen Grafikproblemen und Sachen, die sich noch ändern.

**Gebaut mit KI.** Ich habe GlassDesk zusammen mit einer KI (Claude von Anthropic) entwickelt: Ich habe beschrieben, getestet und entschieden, der Großteil des Codes wurde von der KI geschrieben. Der Code ist offen, damit jeder reinschauen kann, was das Programm macht.

**Kein Apple-Produkt.** GlassDesk hat nichts mit Apple zu tun. Mehr dazu unter [Rechtliches](RECHTLICHES.md).

## Der Notschalter – Windows kommt immer zurück

Das war mir am wichtigsten: Du sollst nie mit einem kaputten Windows dastehen.

- Bevor GlassDesk irgendetwas umstellt (Taskleiste, Mauszeiger, Farben), merkt es sich, wie dein Windows vorher eingestellt war.
- **Beim Beenden wird alles wieder genau so zurückgestellt.** Stürzt GlassDesk ab oder wird es hart beendet, erledigt das ein kleiner zweiter Prozess, der nur darauf wartet. Nach einem Stromausfall holst du alles über den nächsten Start oder „GlassDesk Wiederherstellung“ zurück.
- **Not-Aus:** `Strg + Alt + Shift + Q` beendet GlassDesk sofort und stellt Windows wieder her.
- Falls gar nichts mehr geht: Im Startmenü gibt es **„GlassDesk Wiederherstellung“**. Das ist ein eigenes kleines Programm, das ohne GlassDesk läuft und alles zurücksetzt.
- **Abgesicherter Start:** Shift gedrückt halten, während GlassDesk startet. Dann lädt nur das Symbol im Infobereich, ohne Oberfläche.
- Beim Deinstallieren wird Windows ebenfalls erst zurückgestellt.

Außerdem wichtig:
- Die Windows-Oberfläche (explorer.exe) wird **nicht ersetzt**, sie läuft ganz normal weiter.
- GlassDesk klinkt sich **nicht in andere Programme ein**, nutzt **keine Tastatur-Mitschnitte** und **keine Treiber**. Deshalb sollte es auch keinen Ärger mit Anti-Cheat in Spielen geben.
- Es braucht **keine Administratorrechte**.

## Was drin ist

- **Menüleiste** auf jedem Monitor: aktives Programm, Uhr, Kontrollzentrum, Mitteilungen
- **Dock** mit angehefteten und laufenden Programmen, Papierkorb und Ordnern – Symbole lassen sich per Ziehen umsortieren, in der Windows-Taskleiste angeheftete Store-Apps erscheinen mit. Apps hinzufügen per Rechtsklick → „App zum Dock hinzufügen …“ oder per Ziehen aus Explorer, Explore 26 und Startmenü
- **Explore 26**, ein Dateimanager mit Tabs: Tabs rausziehen, Dateien auf Tabs ziehen, Ordnergrößen, Maus-Seitentasten für zurück/vor, Speicherbalken für Laufwerke, Umbenennen per Klick, neue Dokumente, Rückgängig mit Strg+Z, Datei auf ein Programm ziehen zum Öffnen, Sortierung „Hinzugefügt“ und ein Informationen-Fenster im Mac-Stil
- **Suche** (Alt + Leertaste) für Programme, Dateien, Rechnen und Einstellungen
- **Insel** oben in der Mitte: Musik mit Cover, Spulen, Lautstärke, Wechsel zwischen mehreren Apps mit Medien, Schnellaktionen, eine Ablage für Dateien, Timer, Stoppuhr und Kalender-Erinnerungen
- **Fenster rutschen nicht hinter die Menüleiste**
- **Quick Look**: Datei markieren, Leertaste drücken, Vorschau sehen (Bilder mit Zoom und Drehen, Videos mit Zeitleiste, Musik, PDFs, Texte), mit den Pfeiltasten durchblättern
- **Wallpaper Engine** als Hintergrund-Quelle (Einstellungen → Hintergrundbilder): GlassDesk liegt dann über dem bewegten Hintergrund. Auf Wunsch wird das Bild vom Hauptmonitor auch als Windows-Sperrbildschirm gesetzt (Standbild, das alte Bild wird gesichert)
- **Mit Windows starten** (Einstellungen → Anmeldung, nur wenn du es einschaltest) mit sicherem Start: Nach zwei fehlgeschlagenen Starts oder im abgesicherten Modus von Windows bleibt GlassDesk aus
- **Laptop-Modus** mit Akkuanzeige in der Menüleiste – das Setup fragt, ob es ein PC oder ein Laptop ist
- **AirPods-Karte**: Case öffnen, Akku von links, rechts und Case sehen und mit einem Klick verbinden
- **Speichermodus** (Auto, Leistung, Ausgewogen, Sparsam), damit es auch auf PCs mit 16 GB RAM rund läuft
- **Ton teilen**: Ton gleichzeitig auf zwei Geräten hören, zum Beispiel AirPods und ein Headset für Gäste (Einstellungen → Ton)
- **Einstellungen im Mac-Stil**, inklusive WLAN, Bluetooth, Helligkeit, Ton (mit Liste aller Ausgabegeräte) und einer Seite für Datenschutz
- **Einstellungen bleiben erhalten**: Eine Kopie liegt als `Einstellungen.json` im Programmordner und bleibt auch beim Deinstallieren und Neuinstallieren. Zusätzlich gibt es tägliche Sicherungen, die sich unter Einstellungen → Allgemein wiederherstellen lassen
- **Kalender**, **Widgets** auf dem Schreibtisch

### Tastenkürzel

| Kürzel | Was passiert |
|---|---|
| `Alt + Leertaste` | Suche öffnen |
| `Win + Alt + Leertaste` | Dock und Menüleiste einblenden, auch im Vollbild |
| `Strg + Esc` | Dock und Menüleiste einblenden (statt Startmenü) |
| `Strg + Alt + Shift + Q` | **Not-Aus** |

`Win + Leertaste` allein geht leider nicht, das ist bei Windows fest für die Tastatursprache reserviert.

## Installieren

1. **[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)** (x64) von Microsoft installieren, falls noch nicht vorhanden. Kostenlos.
2. `GlassDesk-Setup-…-beta.exe` unter [Releases](../../releases) herunterladen und starten.
3. Sprache wählen (Deutsch oder English), PC oder Laptop auswählen und die [Nutzungsbedingungen](legal/Nutzungsbedingungen.txt) annehmen. Ohne Zustimmung lässt sich GlassDesk weder installieren noch starten.

Windows zeigt bei neuen Programmen ohne Signatur oft eine SmartScreen-Warnung. Das liegt daran, dass ich kein (teures) Zertifikat habe. Über „Weitere Informationen → Trotzdem ausführen“ geht es weiter. Warum einzelne Virenscanner anschlagen können und was das Setup genau macht, steht in **[docs/VirusTotal.md](docs/VirusTotal.md)**.

**Deinstallieren:** Windows-Einstellungen → Apps → GlassDesk. Dabei bleibt nur `Einstellungen.json` im Programmordner liegen, damit deine Einstellungen nach einer Neuinstallation wieder da sind. Wer sie nicht mehr braucht, löscht den Ordner `%LocalAppData%\Programs\GlassDesk` von Hand.

Die Oberfläche gibt es auf Deutsch und Englisch. Sie richtet sich nach der Windows-Sprache und lässt sich unter Einstellungen → Allgemein → Sprache umstellen.

## Was (noch) nicht geht

Manche Wünsche lassen sich nicht sauber umsetzen, ohne sich in fremde Programme oder in Windows-Systemdateien einzuklinken. Und genau das will ich nicht.

- Die **Speichern-Fenster anderer Programme** bleiben die normalen Windows-Fenster.
- **Mitteilungen anderer Apps** darf GlassDesk nicht lesen, das erlaubt Windows nur Apps aus dem Microsoft Store.
- Die **Windows-Einstellungs-App** selbst lässt sich nicht umgestalten. Die wichtigsten Schalter gibt es dafür direkt in den GlassDesk-Einstellungen.
- Andere Programme behalten ihre eigenen Windows-Fensterknöpfe. Mac-Knöpfe gibt es nur in GlassDesk und Explore 26.

## Eigene Icons

Apple-Icons und das Apple-Logo sind **nicht** dabei und dürfen auch nicht mitgeliefert werden. Ohne eigene Icons nimmt GlassDesk die normalen Windows-Symbole.
Wer die Mac-Icons möchte, legt sie sich selbst auf den PC. Wie das geht und wie die Dateien heißen müssen: **[Icon-Paket/README.md](Icon-Paket/README.md)**.

## Datenschutz

GlassDesk sendet keine Daten an mich oder irgendwen sonst, es gibt keine Statistiken und kein Konto. Einstellungen und Kalender liegen nur auf deinem PC (`%AppData%\GlassDesk` und `Einstellungen.json` im Programmordner).
Einzige Ausnahme: Wenn du im Wetter-Widget eine Stadt einträgst, fragt GlassDesk das Wetter bei [Open-Meteo](https://open-meteo.com) ab. Dabei werden der Stadtname und, wie bei jeder Internetverbindung, deine IP-Adresse übertragen.

## Selbst bauen

Du brauchst das .NET 10 SDK.

```powershell
dotnet build GlassDesk.sln -c Release
.\installer\build-installer.ps1
```

Das Setup landet in `artifacts\installer`.

## Fehler gefunden?

Gerne als [Issue](../../issues) melden – am besten mit einer kurzen Beschreibung, was du gemacht hast. Die Protokolldatei liegt unter `%LocalAppData%\GlassDesk\logs`. Schau sie dir vor dem Hochladen kurz an, sie kann Fenstertitel enthalten.

## Lizenz und Haftung

© 2026 Avand. GlassDesk steht unter der [PolyForm Noncommercial License 1.0.0](LICENSE).

Kurz gesagt:
- ✅ **Erlaubt:** GlassDesk kostenlos benutzen, den Code ändern, eigene Versionen bauen und weitergeben – solange es nicht kommerziell ist.
- ❌ **Nicht erlaubt:** GlassDesk oder darauf aufbauende Software verkaufen, in ein kostenpflichtiges Produkt einbauen oder anders damit Geld verdienen.
- 📝 **Pflicht:** Wer GlassDesk oder Teile davon weitergibt, muss den Copyright-Hinweis und die Lizenz mitgeben. Niemand darf es als seine eigene Software ausgeben.

Wenn du GlassDesk kommerziell nutzen möchtest, frag einfach über ein [Issue](../../issues) nach.

GlassDesk ist ein kostenloses Hobbyprojekt. Die Nutzung erfolgt auf eigene Verantwortung, eine Garantie gibt es nicht. Die gesetzliche Haftung für Vorsatz und grobe Fahrlässigkeit bleibt davon unberührt.

---

# English

**Windows 11 with a Mac look.** GlassDesk puts a menu bar, a dock, its own file manager, search, a control center, widgets and a small island at the top of the screen on top of your Windows desktop.

**This is a beta.** I use it every day, but it is not a finished product. Expect bugs.

**Built with AI.** I developed GlassDesk together with an AI (Claude by Anthropic). I described, tested and decided; most of the code was written by the AI. The code is open so anyone can check what it does.

**Not affiliated with Apple** in any way. See [RECHTLICHES.md](RECHTLICHES.md) (German, with an English summary).

### The emergency switch

- Before GlassDesk changes anything (taskbar, cursor, colors), it saves how your Windows was set up.
- **When it exits, everything is set back exactly as it was.** If GlassDesk crashes or is killed, a small second process takes care of it. After a power failure, the next start or "GlassDesk Recovery" does.
- **Emergency exit:** `Ctrl + Alt + Shift + Q`.
- If nothing works anymore: start **"GlassDesk Recovery"** from the Start menu. It runs without GlassDesk and resets everything.
- Hold **Shift** while GlassDesk starts for a safe start without the interface.

New in 0.7.x: Wallpaper Engine as background source (optionally also as the Windows lock screen picture), opt-in start with Windows with a safe start, laptop mode with battery, adding apps to the dock from the Start menu, more Dynamic Island controls, and settings that survive a reinstall.

GlassDesk does not replace the Windows shell, does not inject code into other programs, uses no keyboard hooks and no drivers, and needs no admin rights.

### Install

Install the free [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64), then run `GlassDesk-Setup-…-beta.exe` from [Releases](../../releases). You have to accept the [terms of use](legal/Terms.txt); without that, GlassDesk neither installs nor starts. Uninstalling keeps only `Einstellungen.json` in the program folder, so your settings come back after a reinstall. The setup and the interface are available in English and German (Settings → General → Language). If a virus scanner complains, see [docs/VirusTotal.md](docs/VirusTotal.md).

### Icons

No Apple icons or logos are included, and they must not be redistributed. You can add your own icons locally, see [Icon-Paket/README.md](Icon-Paket/README.md).

### Privacy

GlassDesk sends no data to me or anyone else. The only network request is the optional weather widget, which asks [Open-Meteo](https://open-meteo.com) for the city you enter.

### License

© 2026 Avand. Licensed under the [PolyForm Noncommercial License 1.0.0](LICENSE): you may use, change and share GlassDesk for free for noncommercial purposes. **Selling it, or software based on it, or any other commercial use is not allowed** without written permission. Keep the copyright notice and the license with every copy. Free hobby project, use at your own risk.
