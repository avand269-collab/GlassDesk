# VirusTotal-Meldungen zum Setup

*English summary at the end.*

Beim Setup von Version 0.7.0 haben auf VirusTotal 2 von 68 Scannern angeschlagen:

| Scanner | Meldung | Art der Erkennung |
|---|---|---|
| Malwarebytes | `MachineLearning/Anomalous.94%` | Machine Learning, keine Signatur |
| SecureAge | `Malicious` | Heuristik / Machine Learning |

Die anderen 66 Scanner (darunter Microsoft Defender, Kaspersky, ESET, Bitdefender) melden nichts. Beide Treffer haben keinen Namen einer bekannten Schadsoftware. Sie sagen nur: „Diese Datei sieht ungewöhnlich aus.“ Hier steht, warum das so war und was sich geändert hat.

## Warum die Datei „ungewöhnlich“ aussah

Das alte Setup (0.7.0) hat sich verhalten wie viele echte Schadprogramme, obwohl es nichts Schädliches tat:

1. **Ein Archiv in einer EXE.** Das ganze Programm lag gepackt in der Setup-Datei und wurde beim Start ausgepackt. Das machen auch sogenannte Dropper.
2. **Versteckte PowerShell.** Zum Installieren hat das Setup ein PowerShell-Skript mit `-ExecutionPolicy Bypass` in einem unsichtbaren Fenster gestartet. Genau dieses Muster bewerten Scanner mit Machine Learning sehr streng.
3. **Keine digitale Signatur.** Ein Code-Signing-Zertifikat kostet jedes Jahr Geld. Für ein kostenloses Hobbyprojekt habe ich keins.
4. **Neue, seltene Datei.** Scanner und Browser kennen die Datei noch nicht, weil sie bisher kaum jemand heruntergeladen hat.

## Was das Setup ab 0.7.1 macht – mit Codezeilen

Das Setup ist jetzt ein normales C#-Programm ohne Skripte. Alles steht in [`installer/GlassDesk.Setup/Program.cs`](../installer/GlassDesk.Setup/Program.cs):

| Zeile | Was passiert |
|---|---|
| 16 | Der einzige Registry-Schlüssel, den das Setup anlegt: `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesk` (nur für den eigenen Benutzer, keine Adminrechte) |
| 35, 74–85 | Läuft GlassDesk schon, wird es über ein eigenes Ereignis (`Local\GlassDesk.Shutdown`) gebeten, sich sauber zu beenden. Kein Prozess wird gewaltsam beendet. |
| 50–51 | Das Programm wird mit `ZipArchive` aus der Setup-Datei nach `%LocalAppData%\Programs\GlassDesk` entpackt. Kein Temp-Ordner, kein Skript. |
| 110–123 | Eintrag unter „Apps“ in den Windows-Einstellungen, damit man GlassDesk normal deinstallieren kann |
| `SetupWizard.cs` 210 | Erst nach einer Rückfrage wird `GlassDesk.exe` gestartet |
| 98 | Verknüpfungen im Startmenü über die normale Windows-Schnittstelle `WScript.Shell` |

Was das Setup **nicht** macht:

- keine PowerShell, keine Batch-Dateien, kein `ExecutionPolicy Bypass`
- keine Adminrechte (siehe [`app.manifest`](../installer/GlassDesk.Setup/app.manifest): `asInvoker`)
- keine Dienste, keine Treiber, keine geplanten Aufgaben, kein Eintrag in `HKLM`
- keine Internetverbindung

Die Deinstallation steckt in [`src/GlassDesk.Recovery/Uninstaller.cs`](../src/GlassDesk.Recovery/Uninstaller.cs). Sie stellt zuerst Windows wieder her, löscht dann den Autostart-Eintrag (Zeile 37) und den Uninstall-Eintrag (Zeile 45). Den Programmordner löscht sie nur, wenn er genau `%LocalAppData%\Programs\GlassDesk` ist (Zeile 52). Dafür wird kurz `cmd.exe` gestartet, weil sich ein laufendes Programm nicht selbst löschen kann.

## Was GlassDesk selbst macht

GlassDesk.exe ändert nur Einstellungen des eigenen Benutzers (HKCU) und stellt sie beim Beenden zurück. Daneben läuft ein kleiner zweiter Prozess (`GlassDesk.Recovery.exe --watch-now`), der nur auf das Ende von GlassDesk wartet und Windows nach einem Absturz zurückstellt. Es nutzt keine Tastatur- oder Maus-Hooks, lädt keinen Code in andere Programme und liest keinen fremden Speicher. Die einzige Netzwerkanfrage ist das Wetter-Widget, und das nur, wenn man selbst eine Stadt einträgt.

## Selbst prüfen

1. Den Code hier lesen. Er ist komplett offen.
2. Selbst bauen und die Datei mit der heruntergeladenen vergleichen:

   ```powershell
   .\installer\build-installer.ps1
   Get-FileHash .\artifacts\installer\GlassDesk-Setup.exe -Algorithm SHA256
   ```

   Die Builds sind deterministisch eingestellt (`Directory.Build.props`). Je nach SDK-Version kann der Hash trotzdem abweichen; dann hilft der Vergleich der entpackten Dateien.
3. Den SHA-256-Wert der heruntergeladenen Datei mit dem Wert unter [Releases](../../../releases) vergleichen.

## Chrome blockiert den Download

Chrome (Safe Browsing) und Windows SmartScreen warnen bei Dateien, die neu, selten und nicht signiert sind. Das ist keine Aussage darüber, ob die Datei schädlich ist, sondern darüber, dass sie noch keinen „Ruf“ hat. In Chrome: Downloads öffnen → bei der Datei „Behalten“ wählen. In Windows: „Weitere Informationen“ → „Trotzdem ausführen“. Mit der Zeit und mehr Downloads verschwinden diese Warnungen meist von selbst.

## Fehlalarme melden

Wer helfen möchte, kann die Datei als Fehlalarm melden:

- Malwarebytes: Forum „False Positives“ unter forums.malwarebytes.com
- SecureAge: über das Kontaktformular auf secureage.com
- Microsoft (falls Defender je anschlägt): microsoft.com/wdsi/filesubmission

---

## English summary

Two of 68 VirusTotal engines (Malwarebytes machine learning and SecureAge) flagged the 0.7.0 setup as “anomalous”. No known malware name was reported. The old setup unpacked an archive and ran a hidden PowerShell script with `-ExecutionPolicy Bypass`, it is unsigned and new. That pattern looks like a dropper to machine-learning scanners. Since 0.7.1 the setup is a plain C# program without any scripts: it unpacks with `ZipArchive` into `%LocalAppData%\Programs\GlassDesk`, creates Start menu shortcuts and one per-user uninstall key, needs no admin rights and makes no network connections. See the line references above, build it yourself with `installer\build-installer.ps1`, and compare SHA-256 hashes.
