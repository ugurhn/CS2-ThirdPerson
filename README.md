# CS2-ThirdPerson
**ThirdPerson plugin for CS2 using native `custom_player_camera` (no OnTick teleport loop).**
**Command: !tp, !thirdperson (css_tp, css_thirdperson)**

![Counter-strike 2 Screenshot 2024 04 07 - 23 46 01 11](https://github.com/UgurhanK/ThirdPerson-WIP/assets/105857708/4d65892b-aa25-4e6d-a58b-68ffb3b7aabe)

## Requirements
- CounterStrikeSharp 1.0.381+ (.NET 10)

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
  "CameraOffsetZ": 12,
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
