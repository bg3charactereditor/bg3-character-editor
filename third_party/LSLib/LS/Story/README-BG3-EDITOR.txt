Osiris story reader/writer from LSLib (https://github.com/Norbyte/lslib, LSLib/LS/Story),
MIT License (see LICENSE-LSLib.txt), copied on 2026-12-31 from the master branch.
DebugExport.cs is not included (it needs Newtonsoft.Json and is not used).
Changes: Database.cs records where each database's fact list starts and ends in the
stream (FactsStart/FactsEnd), so the editor can replace one database's facts in place
and leave every other byte of StorySave.bin exactly as the game wrote it.
