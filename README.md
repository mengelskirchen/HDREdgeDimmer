# HDR Edge Dimmer

Kleines C#-/WinForms-Tool für Windows 11. Es steuert die native Windows-Einstellung
„SDR-Inhaltshelligkeit“ pro HDR-Monitor. Kein Gamma- oder Abdunklungsfilter.

## Start

1. ZIP entpacken und bei Bedarf das [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) installieren.
2. `Build.cmd` doppelklicken. Dies erzeugt eine eigenständig lauffähige x64-EXE im Verzeichnis `publish` (kein .NET-Runtime-Setup auf dem Ziel-PC nötig).
3. `publish\HdrEdgeDimmer.exe` starten. Alternativ Projekt in Visual Studio 2022 öffnen oder `dotnet run` im Projektordner ausführen.

## Bedienung

- Maus am oberen Rand eines beliebigen Bildschirms etwa 200 ms mittig halten (mittlerer Bereich: 190 px breit).
- Den eingeblendeten Regler anklicken oder ziehen. Nur die SDR-Helligkeit dieses Monitors wird geändert. Der aktuelle Wert wird beim Öffnen aus Windows gelesen.
- Nach Verlassen des Panels verschwindet es nach ca. 450 ms. Während des Ziehens bleibt es sichtbar.
- Das Programm läuft im Infobereich weiter. Rechtsklick auf das Symbol: Pausieren, Anzeige-Einstellungen öffnen, Beenden. Doppelklick öffnet das Panel auf dem Monitor unter dem Mauszeiger.
- Optionaler Autostart: `Win + R`, `shell:startup`, eine Verknüpfung zur EXE dort ablegen.

## Technische Details / Einschränkungen

- Die Zuordnung erfolgt über `QueryDisplayConfig` und den GDI-Anzeigenamen; auch identische Monitormodelle lassen sich im erweiterten Desktop getrennt steuern. Duplizierte Anzeigen werden bewusst nicht geändert.
- Die öffentliche Lese-API ist `DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL` (11). Zum Schreiben wird die nicht öffentlich dokumentierte Variante `0xFFFFFFEE` von `DisplayConfigSetDeviceInfo` mit `finalValue = 1` verwendet. Änderungen können durch Windows-/Treiberupdates beeinträchtigt werden. Fehler werden im Panel angezeigt.
- 0–100 % entsprechen 80–480 Nits SDR-Referenzweiß (nicht der physikalischen Hintergrundbeleuchtung). HDR-Filme und native HDR-Spiele werden nicht allgemein gedimmt. HDR aus: keine Änderung.
- Windows 11 24H2+ wird über `GET_ADVANCED_COLOR_INFO_2` erkannt; ältere Systeme verwenden `GET_ADVANCED_COLOR_INFO`.
- Keine Administratorrechte, keine Netzwerkzugriffe zur Laufzeit, keine externen NuGet-Pakete. Der Build kann Internetzugang für .NET-Runtime-Pakete benötigen.
- Quellcode erstellt und statisch geprüft; kein Windows-/Hardware-Laufzeittest und kein kompilierter Build in der Erstellungsumgebung verfügbar.

## Referenzen

- https://learn.microsoft.com/windows/win32/api/wingdi/ns-wingdi-displayconfig_sdr_white_level
- https://github.com/ledoge/set_maxtml/blob/master/main_sdrwhite.c (Referenz zur privaten SET-API)
- https://learn.microsoft.com/windows/win32/api/wingdi/nf-wingdi-querydisplayconfig
