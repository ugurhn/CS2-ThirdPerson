# CS2-ThirdPerson
**ThirdPerson plugin for CS2 using native `custom_player_camera` (no OnTick teleport loop).**
**Command: !tp, !thirdperson (css_tp, css_thirdperson)**

![Counter-strike 2 Screenshot 2024 04 07 - 23 46 01 11](https://github.com/UgurhanK/ThirdPerson-WIP/assets/105857708/4d65892b-aa25-4e6d-a58b-68ffb3b7aabe)

## Requirements
- CounterStrikeSharp 1.0.381+ (.NET 10)

On Windows, `gamedata/thirdperson.json` hooks `CCSCustomPlayerCamera::EyePosition`/`EyeAngles` (only runs for players using third person) so damage and `+use` work from the player's pawn position instead of the camera. If the hook fails (or on Linux until linux signatures are added), `BlockDamage` and `BlockButtons` act as fallback.

## Config
```json
{
  "UseOnlyAdmin": false,
  "OnlyAdminFlag": "@css/slay",
  "StripOnUse": false,
  "BlockDamage": true,
  "BlockButtons": true,
  "CameraOffsetX": -110,
  "CameraOffsetY": 0,
  "CameraOffsetZ": 0,
  "FollowOffsetX": 0,
  "FollowOffsetY": 0,
  "FollowOffsetZ": 0,
  "FollowEyes": true,
  "ClipCameraOffset": true,
  "CameraOffsetReturnStrength": 10,
  "ConfigVersion": 1
}
```

## Translations
Chat messages are in `lang/en.json` and `lang/tr.json`.
