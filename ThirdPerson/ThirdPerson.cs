using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ThirdPerson
{
    public class ThirdPerson : BasePlugin, IPluginConfig<Config>
    {
        public override string ModuleName => "ThirdPerson";
        public override string ModuleVersion => "0.0.5";
        public override string ModuleAuthor => "BoinK & UgurhanK";
        public override string ModuleDescription => "Basic Third Person";

        public Config Config { get; set; } = null!;
        public void OnConfigParsed(Config config) { Config = config; }

        public static Dictionary<CCSPlayerController, CCSCustomPlayerCamera> thirdPersonPool = new();
        public static Dictionary<CCSPlayerController, WeaponList> weapons = new();
        private static Dictionary<CCSPlayerController, uint> camHandles = new();
        private static HashSet<uint> activeCamHandles = new();

        private MemoryFunctionWithReturn<nint, nint, nint>? _eyePosFunc;
        private MemoryFunctionWithReturn<nint, nint, nint>? _eyeAngFunc;
        private bool _eyeHookActive;
        private int _camSvcOff = -1;
        private int _viewEntOff = -1;

        [ThreadStatic] private static int _eyeDepth;
        [ThreadStatic] private static Stack<(int depth, nint ptr, uint saved)>? _eyeStack;

        public override void Load(bool hotReload)
        {
            SetupEyeHooks();

            RegisterListener<Listeners.CheckTransmit>(OnCheckTransmit);
            RegisterListener<Listeners.OnEntityTakeDamagePre>(OnEntityTakeDamagePre);
            HookEntityOutput("func_button", "OnPressed", OnButtonPressed, HookMode.Pre);
            HookEntityOutput("func_rot_button", "OnPressed", OnButtonPressed, HookMode.Pre);
            HookEntityOutput("momentary_rot_button", "OnPressed", OnButtonPressed, HookMode.Pre);
            RegisterEventHandler<EventRoundStart>(OnRoundStart);
            RegisterEventHandler<EventRoundEnd>(OnRoundEnd);
            RegisterEventHandler<EventPlayerDeath>(OnPlayerDeath);
            RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);

            AddCommand("css_tp", "Allows to use thirdperson", OnTPCommand);
            AddCommand("css_thirdperson", "Allows to use thirdperson", OnTPCommand);
        }

        public override void Unload(bool hotReload)
        {
            RemoveEyeHooks();
            UnhookEntityOutput("func_button", "OnPressed", OnButtonPressed, HookMode.Pre);
            UnhookEntityOutput("func_rot_button", "OnPressed", OnButtonPressed, HookMode.Pre);
            UnhookEntityOutput("momentary_rot_button", "OnPressed", OnButtonPressed, HookMode.Pre);
            ClearAllCameras();
        }

        private void SetupEyeHooks()
        {
            _eyeHookActive = false;
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Logger.LogInformation("Eye hooks skipped (no linux signature yet), using fallback block.");
                return;
            }

            try
            {
                _camSvcOff = Schema.GetSchemaOffset("CBasePlayerPawn", "m_pCameraServices");
                _viewEntOff = Schema.GetSchemaOffset("CPlayer_CameraServices", "m_hViewEntity");
                if (_camSvcOff <= 0 || _viewEntOff <= 0) return;

                var gdPath = Path.Combine(ModuleDirectory, "gamedata", "thirdperson.json");
                if (!File.Exists(gdPath)) return;

                using var doc = JsonDocument.Parse(File.ReadAllText(gdPath));
                if (!doc.RootElement.TryGetProperty("signatures", out var sigs)) return;

                var eyePosSig = sigs.GetProperty("CBasePlayerPawn_EyePosition").GetProperty("windows").GetString();
                var eyeAngSig = sigs.GetProperty("CBasePlayerPawn_EyeAngles").GetProperty("windows").GetString();
                if (string.IsNullOrEmpty(eyePosSig) || string.IsNullOrEmpty(eyeAngSig)) return;

                _eyePosFunc = new MemoryFunctionWithReturn<nint, nint, nint>(eyePosSig);
                _eyeAngFunc = new MemoryFunctionWithReturn<nint, nint, nint>(eyeAngSig);
                _eyePosFunc.Hook(OnEyePre, HookMode.Pre);
                _eyePosFunc.Hook(OnEyePost, HookMode.Post);
                _eyeAngFunc.Hook(OnEyePre, HookMode.Pre);
                _eyeAngFunc.Hook(OnEyePost, HookMode.Post);
                _eyeHookActive = true;
                Logger.LogInformation("EyePosition/EyeAngles hooks active.");
            }
            catch (Exception ex)
            {
                RemoveEyeHooks();
                Logger.LogWarning("Eye hooks failed ({Message}), using fallback block.", ex.Message);
            }
        }

        private void RemoveEyeHooks()
        {
            if (_eyePosFunc != null)
            {
                _eyePosFunc.Unhook(OnEyePre, HookMode.Pre);
                _eyePosFunc.Unhook(OnEyePost, HookMode.Post);
                _eyePosFunc = null;
            }
            if (_eyeAngFunc != null)
            {
                _eyeAngFunc.Unhook(OnEyePre, HookMode.Pre);
                _eyeAngFunc.Unhook(OnEyePost, HookMode.Post);
                _eyeAngFunc = null;
            }
            _eyeHookActive = false;
        }

        private HookResult OnEyePre(DynamicHook hook)
        {
            int d = ++_eyeDepth;
            if (activeCamHandles.Count == 0) return HookResult.Continue;

            nint pawnPtr = hook.GetParam<nint>(0);
            if (pawnPtr == 0) return HookResult.Continue;

            nint camSvcPtr = Marshal.ReadIntPtr(pawnPtr, _camSvcOff);
            if (camSvcPtr == 0) return HookResult.Continue;

            nint viewEntPtr = camSvcPtr + _viewEntOff;
            uint cur = unchecked((uint)Marshal.ReadInt32(viewEntPtr));
            if (cur == 0 || cur == uint.MaxValue || !activeCamHandles.Contains(cur))
                return HookResult.Continue;

            Marshal.WriteInt32(viewEntPtr, unchecked((int)uint.MaxValue));
            _eyeStack ??= new Stack<(int, nint, uint)>();
            _eyeStack.Push((d, viewEntPtr, cur));
            return HookResult.Continue;
        }

        private HookResult OnEyePost(DynamicHook hook)
        {
            int d = _eyeDepth--;
            if (_eyeStack != null && _eyeStack.Count > 0 && _eyeStack.Peek().depth == d)
            {
                var entry = _eyeStack.Pop();
                Marshal.WriteInt32(entry.ptr, unchecked((int)entry.saved));
            }
            return HookResult.Continue;
        }

        private void OnCheckTransmit(CCheckTransmitInfoList infoList)
        {
            if (thirdPersonPool.Count == 0) return;

            foreach ((CCheckTransmitInfo info, CCSPlayerController? player) in infoList)
            {
                if (player == null || !player.IsValid) continue;

                foreach (var data in thirdPersonPool)
                {
                    var cam = data.Value;
                    if (cam == null || !cam.IsValid) continue;

                    if (data.Key == player)
                    {
                        info.TransmitEntities.Add(cam);
                    }
                    else
                    {
                        info.TransmitEntities.Remove(cam);
                    }
                }
            }
        }

        private HookResult OnRoundStart(EventRoundStart @event, GameEventInfo info)
        {
            ClearAllCameras();
            return HookResult.Continue;
        }

        private HookResult OnRoundEnd(EventRoundEnd @event, GameEventInfo info)
        {
            ClearAllCameras();
            return HookResult.Continue;
        }

        private HookResult OnPlayerDeath(EventPlayerDeath @event, GameEventInfo info)
        {
            var player = @event.Userid;
            if (player != null)
            {
                RemoveCamera(player, false, false);
                weapons.Remove(player);
            }
            return HookResult.Continue;
        }

        private HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
        {
            var player = @event.Userid;
            if (player != null)
            {
                RemoveCamera(player, false, false);
                weapons.Remove(player);
            }
            return HookResult.Continue;
        }

        private HookResult OnEntityTakeDamagePre(CEntityInstance entity, CTakeDamageInfo info)
        {
            if (_eyeHookActive || !Config.BlockDamage || thirdPersonPool.Count == 0) return HookResult.Continue;

            var attacker = info.Attacker.Value;
            if (attacker == null || !attacker.IsValid || attacker.DesignerName != "player") return HookResult.Continue;

            var pawn = attacker.As<CCSPlayerPawn>();
            var player = pawn.Controller.Value?.As<CCSPlayerController>();
            if (player != null && thirdPersonPool.ContainsKey(player))
            {
                return HookResult.Stop;
            }

            return HookResult.Continue;
        }

        private HookResult OnButtonPressed(CEntityIOOutput output, string name, CEntityInstance activator, CEntityInstance caller, CVariant value, float delay)
        {
            if (_eyeHookActive || !Config.BlockButtons || thirdPersonPool.Count == 0) return HookResult.Continue;
            if (activator == null || !activator.IsValid || activator.DesignerName != "player") return HookResult.Continue;

            var pawn = activator.As<CCSPlayerPawn>();
            var player = pawn.Controller.Value?.As<CCSPlayerController>();
            if (player != null && thirdPersonPool.ContainsKey(player))
            {
                return HookResult.Stop;
            }

            return HookResult.Continue;
        }

        public void OnTPCommand(CCSPlayerController? caller, CommandInfo command)
        {
            if (Config.UseOnlyAdmin && !AdminManager.PlayerHasPermissions(caller, Config.Flag))
            {
                command.ReplyToCommand(Localizer["NoPermission"]);
                return;
            }

            if (caller == null || !caller.IsValid || !caller.PawnIsAlive || caller.PlayerPawn.Value == null)
                return;

            if (!thirdPersonPool.ContainsKey(caller))
            {
                EnableCamera(caller);
            }
            else
            {
                RemoveCamera(caller, true, true);
            }
        }

        public void EnableCamera(CCSPlayerController caller)
        {
            var pawn = caller.PlayerPawn.Value;
            if (pawn == null || !pawn.IsValid || pawn.CameraServices == null) return;

            var cam = Utilities.CreateEntityByName<CCSCustomPlayerCamera>("custom_player_camera");
            if (cam == null || !cam.IsValid) return;

            var kv = new CEntityKeyValues();
            if (pawn.AbsOrigin != null)
            {
                kv.SetVector("origin", pawn.AbsOrigin);
            }
            kv.SetAngle("angles", pawn.EyeAngles);
            kv.SetEHandle("owner", pawn.EntityHandle);
            cam.DispatchSpawn(kv);

            cam.OwnerEntity.Raw = pawn.EntityHandle.Raw;
            cam.Pawn.Raw = pawn.EntityHandle.Raw;
            cam.FollowEntity.Raw = pawn.EntityHandle.Raw;
            cam.FollowEyes = Config.FollowEyes;
            cam.FollowOffset.X = Config.FollowOffsetX;
            cam.FollowOffset.Y = Config.FollowOffsetY;
            cam.FollowOffset.Z = Config.FollowOffsetZ;
            cam.CameraOffset.X = Config.CameraOffsetX;
            cam.CameraOffset.Y = Config.CameraOffsetY;
            cam.CameraOffset.Z = Config.CameraOffsetZ;
            cam.ClipCameraOffset = Config.ClipCameraOffset;
            cam.CameraOffsetReturnStrength = Config.CameraOffsetReturnStrength;
            cam.CameraMode = CustomCameraMode_t.CUSTOM_CAMERA_MODE_FOLLOW_POSITION;

            Utilities.SetStateChanged(cam, "CBaseEntity", "m_hOwnerEntity");
            Utilities.SetStateChanged(cam, "CCSCustomPlayerCamera", "m_hPawn");
            Utilities.SetStateChanged(cam, "CCSCustomPlayerCamera", "m_hFollowEntity");
            Utilities.SetStateChanged(cam, "CCSCustomPlayerCamera", "m_bFollowEyes");
            Utilities.SetStateChanged(cam, "CCSCustomPlayerCamera", "m_vecFollowOffset");
            Utilities.SetStateChanged(cam, "CCSCustomPlayerCamera", "m_vecCameraOffset");
            Utilities.SetStateChanged(cam, "CCSCustomPlayerCamera", "m_bClipCameraOffset");
            Utilities.SetStateChanged(cam, "CCSCustomPlayerCamera", "m_flCameraOffsetReturnStrength");
            Utilities.SetStateChanged(cam, "CCSCustomPlayerCamera", "m_nCameraMode");

            pawn.CameraServices.ViewEntity.Raw = cam.EntityHandle.Raw;
            Utilities.SetStateChanged(pawn, "CBasePlayerPawn", "m_pCameraServices");

            thirdPersonPool[caller] = cam;
            camHandles[caller] = cam.EntityHandle.Raw;
            activeCamHandles.Add(cam.EntityHandle.Raw);
            caller.PrintToChat(Localizer["Prefix"] + Localizer["OnActivated"]);

            if (Config.StripOnUse && pawn.WeaponServices != null)
            {
                pawn.WeaponServices.PreventWeaponPickup = true;

                var weaponList = new WeaponList();
                foreach (var weapon in pawn.WeaponServices.MyWeapons)
                {
                    if (weapon.Value == null || string.IsNullOrEmpty(weapon.Value.DesignerName)) continue;

                    var name = weapon.Value.DesignerName;
                    if (weaponList.weapons.ContainsKey(name))
                    {
                        weaponList.weapons[name]++;
                    }
                    else
                    {
                        weaponList.weapons.Add(name, 1);
                    }
                }

                weapons[caller] = weaponList;
                caller.RemoveWeapons();
            }
        }

        public void RemoveCamera(CCSPlayerController caller, bool notify, bool restoreWeapons)
        {
            if (!thirdPersonPool.TryGetValue(caller, out var cam)) return;
            thirdPersonPool.Remove(caller);
            if (camHandles.TryGetValue(caller, out var raw))
            {
                activeCamHandles.Remove(raw);
                camHandles.Remove(caller);
            }

            if (caller.IsValid && caller.PlayerPawn.IsValid && caller.PlayerPawn.Value != null)
            {
                var pawn = caller.PlayerPawn.Value;
                if (pawn.CameraServices != null)
                {
                    pawn.CameraServices.ViewEntity.Raw = uint.MaxValue;
                    Utilities.SetStateChanged(pawn, "CBasePlayerPawn", "m_pCameraServices");
                }

                if (pawn.WeaponServices != null)
                {
                    pawn.WeaponServices.PreventWeaponPickup = false;
                }

                if (restoreWeapons && Config.StripOnUse && weapons.TryGetValue(caller, out var saved))
                {
                    foreach (var weapon in saved.weapons)
                    {
                        for (int i = 0; i < weapon.Value; i++)
                        {
                            caller.GiveNamedItem(weapon.Key);
                        }
                    }
                    weapons.Remove(caller);
                }

                if (notify)
                {
                    caller.PrintToChat(Localizer["Prefix"] + Localizer["OnDeactivated"]);
                }
            }

            if (cam != null && cam.IsValid)
            {
                cam.CameraMode = CustomCameraMode_t.CUSTOM_CAMERA_MODE_DISABLED;
                Utilities.SetStateChanged(cam, "CCSCustomPlayerCamera", "m_nCameraMode");
                cam.Remove();
            }
        }

        private void ClearAllCameras()
        {
            foreach (var player in thirdPersonPool.Keys.ToList())
            {
                RemoveCamera(player, false, false);
            }
            thirdPersonPool.Clear();
            camHandles.Clear();
            activeCamHandles.Clear();
            weapons.Clear();
        }
    }

    public class WeaponList
    {
        public Dictionary<string, int> weapons = new();
    }

    public class Config : BasePluginConfig
    {
        [JsonPropertyName("UseOnlyAdmin")] public bool UseOnlyAdmin { get; set; } = false;
        [JsonPropertyName("OnlyAdminFlag")] public string Flag { get; set; } = "@css/slay";
        [JsonPropertyName("StripOnUse")] public bool StripOnUse { get; set; } = false;
        [JsonPropertyName("BlockDamage")] public bool BlockDamage { get; set; } = true;
        [JsonPropertyName("BlockButtons")] public bool BlockButtons { get; set; } = true;
        [JsonPropertyName("CameraOffsetX")] public float CameraOffsetX { get; set; } = -110f;
        [JsonPropertyName("CameraOffsetY")] public float CameraOffsetY { get; set; } = 0f;
        [JsonPropertyName("CameraOffsetZ")] public float CameraOffsetZ { get; set; } = 12f;
        [JsonPropertyName("FollowOffsetX")] public float FollowOffsetX { get; set; } = 0f;
        [JsonPropertyName("FollowOffsetY")] public float FollowOffsetY { get; set; } = 0f;
        [JsonPropertyName("FollowOffsetZ")] public float FollowOffsetZ { get; set; } = 0f;
        [JsonPropertyName("FollowEyes")] public bool FollowEyes { get; set; } = true;
        [JsonPropertyName("ClipCameraOffset")] public bool ClipCameraOffset { get; set; } = true;
        [JsonPropertyName("CameraOffsetReturnStrength")] public float CameraOffsetReturnStrength { get; set; } = 10f;
    }
}
