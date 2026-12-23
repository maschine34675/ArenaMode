# Karten und Modi – Stand 12.12.2026

Die gemeinsame Auswahlprüfung gilt im Menü, beim Armieren, bei Wiederholung und
in der Server-Vorbereitung. Historische pauschale Sperren sind entfernt; konkrete
Grenzen der Spawn- und Arealverwaltung bleiben erhalten. Tabelle am 31.10.2026 um
Bowl, Iceberg und Domination, am 12.11.2026 um Chop Shop ergänzt, am 13.11.2026 bei Tactical auf Equator, Iceberg
und Chop Shop nach den neuen Botpunkten von ArenaMapPort (Stand 12.11.2026) neu entschieden, am 13.11.2026 bei Domination um Labs,
Labyrinth und die drei Customs-Areale erweitert, am 14.11.2026 auf ArenaMapPort 0.6.0 bezogen, am 21.11.2026 um Block ergänzt, am 22.11.2026 auf ArenaMapPort 0.7.0 bezogen, am 29.11.2026 um Fort und Skybridge ergänzt (offline geprüft, am 29.11.2026 nativ auf SPT-GPU-2 abgenommen, ohne PFT-Trupp), am 12.12.2026 (ArenaMode 0.8.0) auf ArenaMapPort 1.0.0 bezogen; der übrige Text ist
der Stand vom 17.10.2026, wo nicht anders vermerkt.

| Karte | Deathmatch / Gun Game | Team DM | Domination | Tactical solo / PFT | Zombies solo / PFT |
|---|---|---|---|---|---|
| Factory Tag/Nacht | Ja | Ja | Ja, drei von acht Punkten je Match | Ja | Ja |
| Labs, Labyrinth | Ja | Ja | Ja, Labs drei Punkte (A/B/C, Ebene 1), Labyrinth ein Punkt (X); ohne PitFireTeam | Ja (ohne Kontrollpunkt) | Ja |
| Bay5, Air Pit | Ja | Ja, Teamboxen 2v2–10v10 | Ja, Bay5 ein Punkt, Air Pit zwei | Ja | Ja |
| Bowl | Ja | Ja, Teamboxen 2v2–10v10 | Ja, zwei Punkte | Ja | Ja |
| Iceberg (Karte seit ArenaMapPort 0.5.0; die 17 Botpunkte für Tactical ab ArenaMapPort 0.6.0) | Ja | Ja, Teamboxen 2v2–10v10 | Ja, drei Punkte (A/B/C) | Ja / Ja: 17 Botpunkte, in der alten Kartenmitte mindestens neun über 25 m (bis 12.11.: Nein) | Ja / Ja |
| Chop Shop (Karte und Botpunkte ab ArenaMapPort 0.6.0) | Ja | Ja, Teamboxen 2v2–10v10 | Ja, ein Punkt (X) | Solo ja; PFT nein: in der Hofmitte nur drei bis fünf entfernte Botpunkte (bis 12.11.: Nein) | Solo ja; PFT nein: zu wenig Platz für den Fünfertrupp mit Zombie-Welle |
| Block (Karte seit ArenaMapPort 0.7.0) | Ja | Ja, Teamboxen 2v2–10v10 | Ja, zwei Punkte (A/B) | Ja / Ja: 18 Botpunkte, nach ArenaMapPorts Prüfung überall mindestens elf über 25 m; solo nativ gelaufen, PFT-Trupp nicht | Ja / Ja; solo nativ gelaufen, PFT-Trupp nicht |
| Fort (Karte seit ArenaMapPort 1.0.0) | Ja | Ja, Teamboxen 2v2–10v10 | Ja, zwei Punkte (A/B) | Ja / Ja: 20 Botpunkte, nach ArenaMapPorts Prüfung überall mindestens zehn über 25 m; solo nativ gelaufen (29.11.2026), PFT-Trupp nicht | Ja / Ja; solo nativ gelaufen (29.11.2026), PFT-Trupp nicht |
| Skybridge (Karte seit ArenaMapPort 1.0.0) | Ja | Ja, Teamboxen 2v2–10v10 | Ja, zwei Punkte (A/B) | Ja / Ja: 18 Botpunkte, nach ArenaMapPorts Prüfung überall mindestens zehn über 25 m; solo nativ gelaufen (29.11.2026), PFT-Trupp nicht | Ja / Ja; solo nativ gelaufen (29.11.2026), PFT-Trupp nicht |
| Equator (Tactical: 16 Botpunkte ab ArenaMapPort 0.6.0) | Ja | Ja, Teamboxen 2v2–10v10 | Ja, ein Punkt | Ja / Ja: 16 Botpunkte, neun über 25 m vom Atrium, überall mindestens sechs (bis 12.11.: Nein) | Solo ja; PFT nein: zu wenig Platz für den Fünfertrupp mit Zombie-Welle |
| Customs, ganze Karte | Nein | Nein | Nein | Nein | Nein |
| Drei begrenzte Customs-Areale | Ja, mit Teilnehmerzahl | Ja, 2v2–5v5 | Ja, je Areal drei Punkte (A/B/C), 2v2–5v5; ohne PitFireTeam | Ja, standardmäßig 1v5 / PMC + 1–4 Begleiter gegen fünf | Ja, solo / PMC + 1–4 Begleiter |

Domination gibt es nie mit PitFireTeam, auf ganzen Karten und in den drei Customs-Arealen (Labs, Labyrinth und die Areale seit
13.11.2026, Messwerte und Ablauf in docs/reviews/DOMINATION-VANILLA-MAPS-20261113.md; die ganze Customs-Karte bleibt gesperrt;
im Areal gilt die Teamgröße 2–5 wie im Team DM); sie braucht
BigBrain und Arenas Begleitbibliothek. Auf den portierten Karten nutzt sie dieselben
Teamboxen und Spawn-Tore wie das unabhängige Team DM.

PFT setzt weiterhin die unterstützte Version, 1–4 eingeladene Begleiter und die
geschützte Ausrüstung voraus. Portierte Karten brauchen ArenaMapPort auf Client
und Server; individuelle Karten-Allowlisten bleiben verbindlich. Andere EFT-Karten
werden durch diese Änderung nicht freigegeben.

Karten, die ein anderes Mod zu Arena hinzufügt (zum Beispiel BEAQO), sind hier nicht aufgeführt und nicht geprüft: Mit einem
PitFireTeam-Trupp sind Tactical und Zombies auf ihnen gesperrt, solo und die übrigen Modi (außer Domination) gehen wie auf den
portierten Karten über die allgemeinen Pfade.

Die Prototyp-Karten von HiredOpsMapPort (`hops_bay5`, `hops_terminal3`) sind keine Arena-Karten: ArenaMode kennt ihre
IDs nicht und bietet sie nie an. Das Mod steht seit dem 11.12.2026 nur deshalb auf der Whitelist, damit es neben Arena
geladen bleiben darf (ohne Test aufgenommen).

Für ganze Karten verwenden die Modi überwiegend die bestehenden generischen
Spawnpunkte. Ausnahme: Equator-Team-DM nutzt die ursprünglichen Nord-/Süd-Teamboxen
mit eigenen Arena-Markern für Einstieg und Respawns; siehe
[Equator-Teamstarts](reviews/EQUATOR-TEAM-SPAWNS-REVIEW.md). Auf den übrigen ganzen Karten
braucht Team DM keine vermessenen Fraktionsstarts wie die begrenzten Areale.
Mit aktueller ArenaMapPort-Version bleiben Equators originale Türen während
Vorbereitung und Countdown geschlossen. Der Kampf beginnt erst nach Öffnung
und erfolgreicher Wegeprüfung; bei laufenden Respawns bleiben die Türen offen.
Siehe [Spawn-Tore und Vorbereitungsschutz](reviews/EQUATOR-SPAWN-GATES-20261017.md).
Bay5 hat auch abseits der Spielerstarts genügend Punkte für den Fünfertrupp.
Equator hatte bis 12.11.2026 zwar genügend Punkte am ursprünglichen Spielereinstieg, aber nur vier
mindestens 25 m entfernte Botpunkte vom Atrium (0, 0.2, 2); ein überlebender
PFT-Spieler bleibt beim Rundenwechsel am Ort, deshalb war Tactical gesperrt. Seit dem 13.11.2026
ist Tactical auf Equator solo und mit PFT freigegeben: ArenaMapPort hat am 12.11. Botpunkte
hinzugefügt (16 statt 10), vom Atrium liegen jetzt neun mindestens 25 m entfernt, an jeder Stelle
der Karte mindestens sechs. Der Sicherheitsabstand von 25 m bleibt unverändert und wird nicht
durch erfundene Startpunkte umgangen. Das setzt ArenaMapPort 0.6.0 voraus; ArenaMapPort 0.5.0 hat zehn Botpunkte auf Equator (Iceberg neun), ArenaMode erkennt die
Version nicht: Tactical wird dort trotzdem angeboten, ein Solo-Trupp kann zu knapp oder zu spät eintreffen, und ein
PFT-Tactical-Match kann als No Contest enden.

Zombies mit PFT sind auf Equator ebenfalls ausgeschlossen: Der kompakte Spielraum
ist für den Fünfertrupp zusammen mit den Zombies zu eng. Solo-Zombies bleiben
freigegeben. Die PFT-Sperre gilt auch mit weniger als vier Begleitern. Diese
gemeinsame Auswahlregel gilt auch für gespeicherte Auswahlen,
wiederholte Arm-Anfragen und Server-Vorbereitung; eine Equator-only-Allowliste
bietet folglich keinen PFT-Modus an. Normale PMC-Raids bleiben unverändert.

`ArenaAreaRuntime` aktiviert Wände, Navigation und reservierte Respawns in allen
Arena-Modi. Erst nach der erfolgreichen Navigationsprüfung beginnen Match,
Modus-Timer und Ausrüstungswechsel. PFT wartet ebenfalls und reserviert für seine
1–4 Begleiter getrennte, überprüfte Punkte innerhalb der Kontur. Der native
PFT-Ablauf und die authentifizierten Profile bleiben erhalten.

Unabhängiges Team DM zeigt die Teamgröße: auf Customs 2v2–5v5, in Equators
Teamboxen bis 10v10. Deathmatch und Gun Game behalten ihre Teilnehmerzahl.
Tactical und Zombies verwalten ihre Besetzung selbst.
Auf Customs bleibt eine gültige gespeicherte Kontur erhalten. Eine alte
Ganzkarten-Präferenz wird bei der Menüauswahl auf das erste Areal umgestellt;
ein endgültiger Raid-Start ohne gültige Customs-Kontur wird abgelehnt. Normale
PMC-Raids sind davon nicht betroffen.

Bay5, Equator und Air Pit besitzen gültige KI-Anker, aber keine nativen Deckungspunkte.
Der optionale PFT-Adapter ermittelt deshalb in genau diesen geschützten Arena-Raids
den nächstgelegenen vorhandenen Anker direkt. Er verändert weder PFT-Dateien noch
Kartengeometrie und erfindet keine Deckungspunkte. Die frühere separate Tactical-Sperre
auf Equator gilt seit dem 13.11.2026 nicht mehr (siehe oben); die PFT-Zombie-Sperre bleibt, auch wenn weniger als vier Begleiter eingeladen sind.

Air Pit verwendet seine vier vorhandenen Spieler- und (seit ArenaMapPort 0.6.0) 20 Bot-Spawns (zuvor 14). Eine neue
Kartenstandard-Migration ergänzt nur erkannte frühere Standardlisten; individuelle
Listen und ausdrücklich entfernte oder deaktivierte Karten bleiben erhalten.
Die ursprüngliche nördliche Air-Pit-Teambox liegt außerhalb der aktuellen
Navigationsfläche und wird nicht als fester Teamstart übernommen. Team DM und
Tactical verwenden hier zunächst die allgemeinen Spawnverfahren. Die Freigabe
umfasst kein neues Pickup-Layout; siehe [Air-Pit-Integration](reviews/AIRPIT-INTEGRATION-20261017.md).

Nachtrag 31.10.2026: Air Pit nutzt inzwischen seine ursprünglichen Nord-/Süd-Teamboxen
für Team DM (ArenaMapPort 0.2.2 oder neuer, siehe
[Air-Pit-Teamboxen](reviews/AIRPIT-TEAM-BOXES-REVIEW.md)); der Absatz oben ist der Stand
vom 17.10.

Bowl ist in allen Modi freigegeben; Team DM und Domination nutzen die ursprünglichen
Boxen USEC Ost / BEAR West hinter den Spawn-Toren. Siehe
[Bowl-Freigabe](reviews/BOWL-INTEGRATION-20261023.md) und
[Bowl-Teamboxen](reviews/BOWL-TEAM-BOXES-20261023.md).

Iceberg braucht einen ArenaMapPort-Build, der `arena_iceberg` mitbringt; das veröffentlichte
ArenaMapPort 0.5.0 (07.11.2026) und neuer tun das, 0.4.0 hat kein Iceberg. ArenaMode erkennt die Karte nur an der
vorhandenen, aktivierten Location, nie an der Version. Nur die 17 Botpunkte, die Tactical freigeben, brauchen
ArenaMapPort 0.6.0; mit 0.5.0 läuft Iceberg wie bisher in Gun Game, Deathmatch, Team DM, Domination und Zombies.
Tactical war auf Iceberg solo und mit PFT gesperrt: Von etwa 48 m² in der Kartenmitte
aus lagen nur vier der neun Botpunkte weiter als 25 m entfernt. Seit dem 13.11.2026 ist es
solo und mit PFT freigegeben: ArenaMapPort 0.6.0 bringt 17 Botpunkte, in der
alten Kartenmitte liegen mindestens neun weiter als 25 m entfernt (auf dem Netz mindestens zehn).
Zombies (solo und PFT) bleiben freigegeben, die Karte ist nicht eng. Der Tactical-Kontrollpunkt
gilt hier wie auf Equator, Chop Shop, Block, Fort und Skybridge über die vorhandenen Domination-Punkte (Iceberg: einer
von A/B/C je Runde). In den nativen Läufen vom 13.11.2026 wurde der Punkt auf allen drei Karten in jeder
Runde gesetzt und angesagt; ein Halten des Punkts ist nicht gelaufen (die Testzeiten beenden die Runde, sobald
der Punkt erscheint).
Team DM und Domination nutzen die CheckPoint-Taschen USEC West / BEAR Ost, auf die
geschlossenen Tore zugeschnitten; Domination hat drei Punkte A/B/C. Der native
GPU-Lauf vom 31.10.2026 steht im [Bericht](reports/2026-10/GPU-ICEBERG-20261031.md); Tactical lief am
13.11.2026 solo und mit PFT ([Bericht](reports/2026-11/GPU-SPAWN-ROWS-20261113.md)).
Siehe [Iceberg-Integration](reviews/ICEBERG-INTEGRATION-20261031.md).

Chop Shop (ArenaMapPort-ID `arena_autoservice`) braucht einen ArenaMapPort-Build, der diese Karte
mitbringt; das ist ArenaMapPort 0.6.0, auch für die Botpunkte unten.
ArenaMapPort 0.5.0 hat kein Chop Shop, dort wird die Karte nicht angeboten; ArenaMode erkennt die
Karte nur an der vorhandenen, aktivierten Location, nie an der Version. Tactical ist seit dem
13.11.2026 solo freigegeben und mit PFT gesperrt: Die Karte hat 16 Botpunkte (bis 12.11. sieben,
damals war Tactical ganz gesperrt); von jedem Spielerstart liegen 11 bis 13 weiter als 25 m entfernt,
von der Hofmitte fünf, mindestens drei in x -377..-373,5, z 485..489. Solo braucht nie genau fünf (ein kleinerer
oder späterer Trupp ist möglich; der Trupp wird angefordert, bevor der Überlebende zur Rundenpause auf einen
Spielerstart versetzt wird, und seine Punkte werden gewählt, wenn die Profile eintreffen; in den nativen Läufen
vom 13.11. war die Versetzung dann schon geschehen, der Code garantiert es nicht); ein
PFT-Anführer bleibt stehen, und fehlende Punkte beenden dort das ganze Match ohne Ergebnis.
Zombies mit PFT sind gesperrt (die zusammenhängende Lauffläche hat nur 1.916 m², dazu
1–2,4 m enge Gänge an den Toren); solo bleiben Zombies freigegeben. Team DM und Domination nutzen
die ursprünglichen Taschen USEC Ost / BEAR West; Domination hat einen Punkt (X). Empfohlen und
Standard sind seit dem 22.11.2026 wieder sechs Teilnehmer (in 0.6.0 acht; bis 12.11. sechs, als es sieben Botpunkte gab);
eine gespeicherte Zahl bleibt, eine frische Konfiguration beginnt bei sechs. Der native Lauf auf GPU-2 am 12.11.2026 (Menü, Deathmatch,
Team DM 4v4 und 10v10 mit gehaltenen Toren, Domination, Zombies solo, PMC-Kontrolle) lief ohne Fehler;
die Boxhöhe (−4,8 bis −1,0) und der Domination-Punkt (−369,290 / −3,805 / 499,490) haben gehalten. Der
Tor-Watchdog beträgt 15 s. Die beiden bekannten Grenzen dieses Laufs (Domination setzte nur 5 von 6 Pickups,
in der Hofmitte gab es eine tote Stelle für Zombie-, Deathmatch- und Gun-Game-Spawns) kamen von den sieben
Botpunkten und sind mit den 16 Botpunkten weg: Auf GPU-2 am 13.11.2026 setzte Domination 6 von 6 Pickups,
solo Zombies aus der Hofmitte füllten 32 von 32. Solo-Tactical lief am 13.11.2026 über drei Runden. Nicht gelaufen sind unter anderem PFT, Gun Game und ein zu
Ende gespieltes Match. Beide Ausgänge
liegen seit dem 12.11. in den Teamtaschen; ArenaMode deaktiviert die Extraktion, die Flares markieren nur die Taschen. Siehe
[Chop-Shop-Integration](reviews/CHOP-SHOP-INTEGRATION-20261112.md), den
[nativen Bericht](reports/2026-11/GPU-CHOP-SHOP-20261112.md) und die
[Folgeentscheidung zu den neuen Botpunkten](reviews/SPAWN-ROWS-FOLLOWUP-20261113.md).

Block (ArenaMapPort-ID `arena_yard`, Arenas eigener Name; mit dem Customs-Areal Yard hat die Karte nichts zu tun)
braucht einen ArenaMapPort-Build, der diese Karte mitbringt. Das ist ArenaMapPort 0.7.0 (22.11.2026); ArenaMapPort
0.6.0 hat kein Block. ArenaMode 0.8.0 und 0.8.1 sind für ArenaMapPort 1.0.0 gebaut (Block ist seit ArenaMapPort 0.7.0
enthalten, ebenso in 1.0.0); ArenaMode erkennt die Karte nur an der
vorhandenen, aktivierten Location, nie an der Version. Ohne einen solchen Build wird die Karte nicht angeboten, alles
andere läuft mit 0.6.0 wie mit ArenaMode 0.6.0. Alle Modi sind freigegeben, auch Tactical und
Zombies mit PFT-Trupp: Die Karte hat 18 Botpunkte, und nach ArenaMapPorts eigener Prüfung auf dem gebauten Netz
liegen von jeder Stelle außerhalb der beiden Taschen mindestens elf davon weiter als 25 m entfernt (mit ArenaModes
Auswahlcode ist das nicht gelaufen). Team DM und Domination nutzen die ursprünglichen Taschen USEC Süd (erhöhte
Plattform hinter der aufsteigenden Gondel) / BEAR Nord (Raum hinter den zwei Torflügeln); Domination hat zwei
Punkte (A und B). Standard sind acht Teilnehmer, der Tor-Watchdog beträgt 15 s. Nativ auf GPU-2 am 21.11.2026
(Build 0.6.0+fb2b3af6) gelaufen sind Deathmatch mit acht Teilnehmern, Team DM 4v4 und 10v10, Domination 4v4, Zombies
solo und Tactical solo; dabei gab es keine Warnung und keinen Fehler im Log. Der erste Team-DM-Start mit dem Build
davor wurde abgelehnt (USEC 0/10 sichere Plätze), weil die Startpunkte der Südplattform 0,10 m unter ihrem Boden
liegen; sieben davon tragen seitdem den gemessenen Boden. Nicht gelaufen: PFT-Trupp auf dieser Karte, Gun Game,
Deathmatch mit mehr als acht Teilnehmern, ein bis zum Ergebnis gespieltes Match, ein Spieler in der Südtasche,
nichts davon gehört. README, Forge-Text und Whitelist nennen die Karte seit ArenaMode 0.7.0 und ArenaMapPort 0.7.0. Siehe [Block-Integration](reviews/BLOCK-INTEGRATION-20261121.md).

Fort (ArenaMapPort-ID `arena_prison`) und Skybridge (`arena_railwaystation`) sind seit dem 29.11.2026 in allen Modi
freigegeben (Zweig `feature/fort-skybridge`, am selben Tag als `d17c06d9` nach `master` gemergt, gepusht).
Die Entscheidungen stammen vom Orchestrator,
der Besitzer hat sie am 29.11.2026 bestätigt („Entscheidungen passen“). Beide Karten gibt es nur in einem ArenaMapPort-Build, der sie mitbringt. Das ist
seit dem 03.12.2026 das veröffentlichte ArenaMapPort 1.0.0 (0.7.0 hat keine der beiden Karten; der Testbuild vom 29.11.2026
meldete sich noch als `0.7.0`). Die Whitelist nennt ArenaMapPort 1.0.0 seit dem 07.12.2026. ArenaMode erkennt die Karten nur an der vorhandenen,
aktivierten Location, nie an der Version, und ohne einen solchen Build werden sie nicht angeboten. Alle Modi sind
freigegeben, auch Tactical und Zombies mit PFT-Trupp: Fort hat 20, Skybridge 18 Botpunkte, und nach ArenaMapPorts
eigener Prüfung auf dem gebauten Netz liegen von jeder Stelle außerhalb der Taschen mindestens zehn davon weiter als
25 m entfernt (mit ArenaModes Auswahlcode ist das nicht gelaufen; die Prüfungen `FORT-GRID` und `SKYBRIDGE-GRID` liefen offline
mit 11 und 10, und fällt eine unter fünf, wird die PFT-Freigabe neu entschieden, die Zahl nicht neu gesetzt; ein
PFT-Trupp lief auf keiner der beiden Karten nativ). Team DM und Domination nutzen die ursprünglichen Taschen: Fort USEC Nord (Gang hinter dem
Fallgitter) / BEAR Süd (Turmraum hinter dem Tor; die Box ist gedreht und hat keinen Torschnitt, rund 38 m² Hof vor dem
Tor liegen darin), Skybridge USEC Ost / BEAR West (je ein Raum hinter zwei Schiebetüren). Domination hat auf beiden
Karten zwei Punkte (A und B). Standard sind acht Teilnehmer, der Tor-Watchdog beträgt die üblichen 10 s. **Nativ abgenommen**
wurde am 29.11.2026 auf SPT-GPU-2 gegen den unveröffentlichten MapPort-Build `0.7.0+872db46a`, nachdem die Arbeiten an den
Karten fertig waren: Team DM (Fort 4v4 und 10v10, Skybridge 10v10), Domination, Deathmatch, Zombies solo, Tactical solo
und eine normale PMC-Runde liefen auf beiden Karten, mit zehn von zehn sicheren Plätzen je Seite, Toröffnung 2,00 bis
3,01 s nach der Freigabe und ohne Fehlerzeile ([Bericht](reports/2026-11/GPU-FORT-SKYBRIDGE-20261129.md)). Nicht
gelaufen sind unter anderem jeder PFT-Trupp, Gun Game, ein Start in einer Ausgangsbox, ein Spieler auf einem
USEC-Startpunkt und ein bis zum Ergebnis gespieltes Match. README, Forge-Text und Whitelist nennen die Karten seit
ArenaMode 0.8.0 und ArenaMapPort 1.0.0.
Siehe [Fort-und-Skybridge-Integration](reviews/FORT-SKYBRIDGE-INTEGRATION-20261129.md).

Quellprüfung, Daten und Offline-Nachweise: `CUSTOMS-ALL-MODES-REVIEW.md`,
`PFT-PORTED-MAPS-REVIEW.md` und die ursprüngliche Analyse `MAP-MODE-ACCESS-REVIEW.md`.
Native Abnahme ist separat im aktuellen GPU-Bericht/Handoff dokumentiert; die
Freigabematrix behauptet keinen vollständigen Dauertest aller Kombinationen.

Hinweis für Testautomatisierung: Die externe UiBridge-`gpu-run raid`-Tabelle vom
17.10.2026 kennt AirPit noch nicht. Neue Kombinationen bis zu deren
Aktualisierung über die echten Menübuttons auswählen; ihre alte Ablehnung ist
keine Arena-Laufzeitsperre. Bay5-Zeiten und Equator-Wetter bleiben ArenaMapPort-Sache.
