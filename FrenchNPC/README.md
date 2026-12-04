# FrenchNPC

A Dalamud plugin for Final Fantasy XIV that switches **all NPC dialogue** from English to French without changing any other game text (items, skills, tooltips, maps, gear, or UI).

## Features
- **NPC Dialogue Boxes & Choices**: Translates `Talk`, `TalkSubtitle`, `SelectString`, `CutSceneSelectString`, and `SelectIconString` dialogue prompts and choices.
- **Battle Dialogue**: Translates in-duty and FATE `_BattleTalk` popups.
- **Overhead Speech Bubbles**: Translates `NpcYell` / `Balloon` speech bubbles above NPCs.
- **Native Parameter Formatting**: Intercepts raw `SeString`s before formatting so player names, numbers, and French gendered agreements are evaluated natively by the game.
- **Selective Scope**: Only NPC dialogue sheets (`quest/*`, `cut_scene/*`, `custom/*`, `opening/*`, `story/*`, `NpcYell`, `Balloon`, `DefaultTalk`, `CustomTalk`, `ContentTalk`, `ContentNpcTalk`, `ContentDirectorBattleTalk`, `SwitchTalk`, `TopicSelect`, `CraftLeveTalk`, `InstanceContentTextData`, etc.) are translated.
- **Optional Speaker Names**: Optionally translate NPC speaker names (`ENpcResident`, `BNpcName`) via settings (off by default).

## Commands
- `/fnpc` or `/frenchnpc` — Open the settings window
- `/fnpc on` — Switch NPC dialogue to French
- `/fnpc off` — Switch NPC dialogue back to English
- `/fnpc toggle` — Toggle between French and English NPC dialogue
