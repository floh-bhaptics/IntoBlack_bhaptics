// Draft hooks for IntoBlack_bhaptics, based on the MelonLoader-generated Assembly-CSharp.dll (Il2Cpp proxies).
// UNTESTED: names and signatures come from the interop metadata. Each patch logs first, so you can see in
// the MelonLoader console which ones actually fire before you tune the effects.

using HarmonyLib;
using Il2Cpp;                                 // Haptics, PulseType, HapticPulse, PlayerHealth, WepHandBhv, DeathHandler, PlayerProxy, HandRecoil, Locom, LocomAudio, Chest
using Il2CppGameplay.Weapons;                 // GunShootRecoilView, GunAmmoBatteryBhv, GunChargeView, GunShootLauncherView
using Il2CppGameplay.Storage;                 // MatterStorage
using Il2CppGameplay.Collection.Mining;       // ImpactHammer
using Il2CppItems;                            // ToolType
using Il2CppTBM.AI;                           // HitData
using MelonLoader;
using MyBhapticsTactsuit;
using UnityEngine;
using Il2CppInputs.MiningLaser;               // MiningLaserState, MiningLaserView
using Il2CppGameplay.Collection.Instancing;   // HammerableLogic, HammerableLogicList
using Il2CppUI.Menus;                         // Tooltip
using Il2CppUI.Menus.Crafting;                // CraftingMenu, RecipeDisplay
using AnomalyPortal = Il2CppGameplay.Anomaly.AnomalyPortal.AnomalyPortal;

[assembly: MelonInfo(typeof(IntoBlack_bhaptics.IntoBlack_bhaptics), "IntoBlack_bhaptics", "1.0.0", "Florian Fahrenberger")]
[assembly: MelonGame("The Binary Mill", "Into Black")]
[assembly: HarmonyDontPatchAll] // we patch each hook class ourselves, so one bad hook can't take down the rest

namespace IntoBlack_bhaptics
{
    public class IntoBlack_bhaptics : MelonMod
    {
        public static TactsuitVR tactsuitVr = null!;

        public override void OnInitializeMelon()
        {
            try
            {
                tactsuitVr = new TactsuitVR();
                tactsuitVr.PlaybackHaptics("HeartBeat");
            }
            catch (Exception e) { LoggerInstance.Error($"bHaptics init failed: {e}"); }

            // Settings in UserData\MelonPreferences.cfg, so hooks can be switched off without recompiling
            var cat = MelonPreferences.CreateCategory("IntoBlack_bhaptics");
            var disabled = cat.CreateEntry("DisabledHooks", "",
                description: "Comma-separated hook class names or prefixes to skip, e.g. \"Disc_,Player_Damage\"");
            var trace = cat.CreateEntry("TraceHooks", true,
                description: "Log the name of every hook when it runs (max once per second per hook)");
            MelonPreferences.Save();
            Hooks.Trace = trace.Value;
            var off = disabled.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            int ok = 0, failed = 0, skipped = 0;
            foreach (var t in typeof(Hooks).GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
            {
                if (!t.IsDefined(typeof(HarmonyPatch), false)) continue;
                if (off.Any(o => t.Name.StartsWith(o, StringComparison.OrdinalIgnoreCase))) { skipped++; LoggerInstance.Msg($"Skipped {t.Name}"); continue; }
                try
                {
                    var targets = HarmonyInstance.CreateClassProcessor(t).Patch();
                    ok++;
                    LoggerInstance.Msg($"Patched {t.Name} -> {string.Join(", ", targets.Select(m => m.DeclaringType?.Name + "." + m.Name))}");
                }
                catch (Exception e) { failed++; LoggerInstance.Error($"Patch {t.Name} failed: {e.GetBaseException().Message}"); }
            }
            LoggerInstance.Msg($"Hooks patched: {ok}, failed: {failed}, skipped: {skipped}");
        }

    }
    internal static class Hooks
    {
        static TactsuitVR? Suit => IntoBlack_bhaptics.tactsuitVr;
        static void Log(string s) => MelonLogger.Msg("[hook] " + s);

        // Every postfix body runs through this: an exception escaping into the
        // native Il2Cpp call stack can kill the game, so it must never leave a hook.
        static readonly Dictionary<string, float> _lastError = new();
        internal static bool Trace = true;
        static readonly Dictionary<string, float> _lastTrace = new();
        static void Safe(string hook, Action body)
        {
            if (Trace)
            {
                try
                {
                    float now = Time.realtimeSinceStartup;
                    if (!_lastTrace.TryGetValue(hook, out float t) || now - t >= 1f) { _lastTrace[hook] = now; MelonLogger.Msg($"[trace] {hook}"); }
                }
                catch { }
            }
            try { body(); }
            catch (Exception e)
            {
                try
                {
                    float now = Time.realtimeSinceStartup;
                    if (_lastError.TryGetValue(hook, out float t) && now - t < 5f) return; // don't spam per-frame hooks
                    _lastError[hook] = now;
                    MelonLogger.Warning($"[hook] {hook} threw {e.GetType().Name}: {e.Message}");
                }
                catch { }
            }
        }

        // Null-safe "is this hand the local player's?" (also catches destroyed Unity objects)
        static bool IsLocalHand(WepHandBhv? hand)
        {
            if (hand == null) return false;
            var player = hand.player;
            return player != null && player.IsLocalPlayer;
        }
        static WepHandBhv? HandOf(WepHandLink? link) => link == null ? null : link.hand;
        static bool IsLocalPlayerHealth(PlayerHealth? h)
        {
            if (h == null) return false;
            var local = PlayerHealth._local;
            return local != null && h.Pointer == local.Pointer;
        }

        // For per-frame hooks: log a key at most every <interval> seconds
        static readonly Dictionary<string, float> _lastLog = new();
        static void LogThrottled(string key, string s, float interval = 0.5f)
        {
            float now = Time.realtimeSinceStartup;
            if (_lastLog.TryGetValue(key, out float t) && now - t < interval) return;
            _lastLog[key] = now;
            Log(s);
        }

        // ------------------------------------------------------------------
        // 0) DISCOVERY: the game's own controller / PSVR2-headset haptics.
        //    Play a session with these on and you get a list of every haptic
        //    "event" the developers already defined. PlayCurve(string) is especially
        //    useful because the curve names come from game data and aren't in the DLL.
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(Haptics), nameof(Haptics.PlayCurve), new[] { typeof(string), typeof(bool) })]
        class Disc_PlayCurve { static void Postfix(string name, bool onLeft) => Safe("Disc_PlayCurve", () => Log($"Haptics.PlayCurve '{name}' left={onLeft}")); }

        [HarmonyPatch(typeof(Haptics), nameof(Haptics.Pulse), new[] { typeof(PulseType), typeof(bool) })]
        class Disc_PulseType { static void Postfix(PulseType type, bool onLeft) => Safe("Disc_PulseType", () => Log($"Haptics.Pulse {type} left={onLeft}")); }

        [HarmonyPatch(typeof(Haptics), nameof(Haptics.Pulse), new[] { typeof(HapticPulse), typeof(bool) })]
        class Disc_PulseStruct { static void Postfix(HapticPulse pulse, bool onLeft) => Safe("Disc_PulseStruct", () => Log($"Haptics.Pulse amp={pulse.amplitude} dur={pulse.duration} left={onLeft}")); }

        [HarmonyPatch(typeof(Haptics), nameof(Haptics.PulseHMD), new[] { typeof(float), typeof(float) })]
        class Disc_PulseHMD { static void Postfix(float amplitude, float duration) => Safe("Disc_PulseHMD", () => Log($"Haptics.PulseHMD amp={amplitude} dur={duration}")); }

        // ------------------------------------------------------------------
        // 1) RECOIL
        // ------------------------------------------------------------------
        // The game calls HandRecoil.ApplyRecoil from GunShootRecoilView.ApplyRecoil, which makes it a good fallback if OnShoot doesn't fire.
        [HarmonyPatch(typeof(HandRecoil), nameof(HandRecoil.ApplyRecoil))]
        class Recoil_Hand
        {
            static void Postfix(HandRecoil __instance, float force) => Safe("Recoil_Hand", () =>
            {
                if (__instance == null) return;
                // Find the hand that owns this HandRecoil (WepHandBhv.recoil points to it)
                var left = WepHandBhv.left;
                var leftRecoil = left == null ? null : left.recoil;
                bool isLeft = leftRecoil != null && leftRecoil.Pointer == __instance.Pointer;
                Log($"HandRecoil.ApplyRecoil left={isLeft} force={force}");
                Suit?.GunRecoil(!isLeft);
            });
        }

        // Grenade launcher: the explosion is a separate event
        [HarmonyPatch(typeof(GunShootLauncherView), nameof(GunShootLauncherView.OnExplode))]
        class Launcher_Explode { static void Postfix() => Safe("Launcher_Explode", () => { Log("Launcher explode"); /* distance check → "ExplosionBelly"? */ }); }

        // ------------------------------------------------------------------
        // 2) RELOAD / CHARGE
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(GunAmmoBatteryBhv), nameof(GunAmmoBatteryBhv.Reload))]
        class Reload_Start
        {
            static void Postfix(GunAmmoBatteryBhv __instance) => Safe("Reload_Start", () =>
            {
                if (__instance == null) return;
                var hand = HandOf(__instance.wepLink);
                if (!IsLocalHand(hand)) return;
                Log($"Reload start left={hand!.isLeft}");
            });
        }

        [HarmonyPatch(typeof(GunAmmoBatteryBhv), nameof(GunAmmoBatteryBhv.FinishReloading))]
        class Reload_Finish { static void Postfix(bool fast) => Safe("Reload_Finish", () => Log($"Reload finished fast={fast}")); } // "fast" = active-reload window hit

        // ------------------------------------------------------------------
        // 3) GETTING HIT / SHIELD / LOW HEALTH / DEATH
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth._ApplyDamage))]
        class Player_Damage
        {
            static void Postfix(PlayerHealth __instance, HitData data) => Safe("Player_Damage", () =>
            {
                if (!IsLocalPlayerHealth(__instance)) return;
                float angle = HitAngle(data.dir);
                Log($"Damage {data.damage} ammo={data.ammo} crit={(bool)data.critical} angle={angle} hp={PlayerHealth.HealthNorm}");
                Suit?.PlayBackHit("BulletHit", angle, 0f);
                CheckLowHealth(__instance);
            });
        }

        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.Heal))]
        class Player_Heal { static void Postfix(PlayerHealth __instance) => Safe("Player_Heal", () => { if (!IsLocalPlayerHealth(__instance)) return; Log("Heal"); CheckLowHealth(__instance); }); }

        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.AddShield))]
        class Player_Shield { static void Postfix(PlayerHealth __instance) => Safe("Player_Shield", () => { if (IsLocalPlayerHealth(__instance)) Log("AddShield"); }); }

        [HarmonyPatch(typeof(DeathHandler), nameof(DeathHandler.HandleLocalClientDeath))]
        class Player_Death { static void Postfix() => Safe("Player_Death", () => { Log("Local death"); Suit?.StopAllHapticFeedback(); }); }

        [HarmonyPatch(typeof(DeathHandler), nameof(DeathHandler.HandleLocalClientRevive))]
        class Player_Revive { static void Postfix() => Safe("Player_Revive", () => Log("Local revive")); }

        static void CheckLowHealth(PlayerHealth h)
        {
            if (h == null || Suit == null) return;
            if (!h.IsDead && PlayerHealth.HealthNorm < 0.25f) Suit.StartHeartBeat();
            else Suit.StopHeartBeat();
        }

        // Converts the hit direction into the xz angle that PlayBackHit expects (0 = front, clockwise)
        static float HitAngle(Vector3 hitDir)
        {
            var head = GameCam.tf;                         // static: the local player's camera transform
            if (head == null || hitDir == Vector3.zero) return 0f;
            Vector3 from = -hitDir; from.y = 0;               // direction the shot came from
            Vector3 fwd = head.forward; fwd.y = 0;
            float a = Vector3.SignedAngle(fwd, from, Vector3.up);
            return (a + 360f) % 360f;
        }

        // ------------------------------------------------------------------
        // 4) HOLSTER / TOOL SWITCH
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(WepHandBhv), nameof(WepHandBhv.Select))]
        class Tool_Select
        {
            static void Postfix(WepHandBhv __instance, ToolType tool, bool instant) => Safe("Tool_Select", () =>
            {
                if (instant || !IsLocalHand(__instance)) return;
                Log($"Select {tool} left={__instance.isLeft}");  // ToolType.None == holstered/empty hand
            });
        }

        // ------------------------------------------------------------------
        // 5) RESOURCES / MINING / LOOT
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(MatterStorage), nameof(MatterStorage.Collect))]
        class Matter_Collect { static void Postfix(int elementId, int amount) => Safe("Matter_Collect", () => Log($"Collect element={elementId} amount={amount}")); }

        [HarmonyPatch(typeof(MatterStorage), nameof(MatterStorage.Deposit))]
        class Matter_Deposit { static void Postfix() => Safe("Matter_Deposit", () => Log("Deposit suit matter")); }

        [HarmonyPatch(typeof(ImpactHammer), nameof(ImpactHammer.OnHit))]
        class Hammer_Hit
        {
            static void Postfix(ImpactHammer __instance, Collision collision, bool thrown) => Safe("Hammer_Hit", () =>
            {
                if (thrown || __instance == null) return;
                var hand = HandOf(__instance.wepLink);
                if (!IsLocalHand(hand)) return;
                float v = collision == null ? 0f : collision.relativeVelocity.magnitude;
                Log($"Hammer hit left={hand!.isLeft} v={v}");
            });
        }

        [HarmonyPatch(typeof(Chest), nameof(Chest.Open))]
        class Chest_Open { static void Postfix() => Safe("Chest_Open", () => Log("Chest open")); }

        // ------------------------------------------------------------------
        // 5b) MINING LASER
        // ------------------------------------------------------------------
        // Networked on/off switch for the laser (runs for every player, so check the log for duplicates in multiplayer)
        [HarmonyPatch(typeof(MiningLaserState), nameof(MiningLaserState.UpdateFiring))]
        class Laser_Firing { static void Postfix(bool on) => Safe("Laser_Firing", () => Log($"MiningLaser firing={on}")); }

        // Called every frame while the beam is drawn; didHit = the beam touches something (= is actually mining)
        static readonly Dictionary<bool, bool> _laserHit = new();
        [HarmonyPatch(typeof(MiningLaserView), nameof(MiningLaserView.SetLaser))]
        class Laser_Beam
        {
            static void Postfix(MiningLaserView __instance, bool didHit) => Safe("Laser_Beam", () =>
            {
                if (__instance == null) return;
                var hand = HandOf(__instance.wepLink);
                if (!IsLocalHand(hand)) return;
                bool left = hand!.isLeft;
                if (_laserHit.TryGetValue(left, out bool prev) && prev == didHit) return; // only log changes
                _laserHit[left] = didHit;
                Log($"MiningLaser beam left={left} hitting={didHit}");
            });
        }

        // ------------------------------------------------------------------
        // 5c) LIGHT FLARES (torch / flare gun)
        // ------------------------------------------------------------------
        // Bhv = local input logic, so this should only fire for your own shots
        [HarmonyPatch(typeof(GunShootLightFlareBhv), nameof(GunShootLightFlareBhv.Shoot))]
        class Flare_Shoot
        {
            static void Postfix(GunShootLightFlareBhv __instance) => Safe("Flare_Shoot", () =>
            {
                if (__instance == null) return;
                var hand = HandOf(__instance.wepLink);
                Log($"LightFlare shoot left={(hand == null ? "?" : hand.isLeft.ToString())} local={IsLocalHand(hand)}");
            });
        }

        [HarmonyPatch(typeof(LightFlare), nameof(LightFlare.Launch))]
        class Flare_Launch { static void Postfix(bool isLocal, int player) => Safe("Flare_Launch", () => Log($"LightFlare.Launch isLocal={isLocal} player={player}")); }

        // ------------------------------------------------------------------
        // 5d) MINING AXE / IMPACT HAMMER (extra candidates next to ImpactHammer.OnHit)
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(ImpactHammer), nameof(ImpactHammer.OnHeld))]
        class Hammer_Held { static void Postfix(bool on) => Safe("Hammer_Held", () => Log($"Hammer held={on}")); }

        // Impact effect incl. surface layer and velocity -> good for scaling intensity
        [HarmonyPatch(typeof(ImpactHammerView), nameof(ImpactHammerView.PlayImpact))]
        class Hammer_Impact { static void Postfix(int layer, float vel) => Safe("Hammer_Impact", () => Log($"Hammer impact layer={LayerMask.LayerToName(layer)} vel={vel}")); }

        // Any hit on rocks/crystals/ore ("hammerables"); ammo tells us whether it came from the hammer, a gun, ...
        [HarmonyPatch(typeof(HammerableLogic), nameof(HammerableLogic.ReportHit))]
        class Hammerable_Hit { static void Postfix(HitData data) => Safe("Hammerable_Hit", () => Log($"Hammerable hit ammo={data.ammo} dmg={data.damage}")); }

        // ------------------------------------------------------------------
        // 5e) COLLECTING RESOURCES (Collect above may be inlined; these are bigger)
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(MatterStorage), nameof(MatterStorage.TryCollect))]
        class Matter_TryCollect
        {
            static void Postfix(bool __result, int elementId, int amount, int collectingPlayerId, bool localOnlyCollection)
                => Safe("Matter_TryCollect", () => Log($"TryCollect ok={__result} element={elementId} amount={amount} player={collectingPlayerId} localOnly={localOnlyCollection}"));
        }

        [HarmonyPatch(typeof(HammerableLogicList), nameof(HammerableLogicList.ApplyReward))]
        class Hammerable_Reward { static void Postfix(int collectingPlayerId) => Safe("Hammerable_Reward", () => Log($"Hammerable reward player={collectingPlayerId}")); }

        [HarmonyPatch(typeof(ItemOrb), nameof(ItemOrb.Collect))]
        class Orb_Collect { static void Postfix() => Safe("Orb_Collect", () => Log("ItemOrb collect")); }

        [HarmonyPatch(typeof(MatterStorage), nameof(MatterStorage.TriggerDepositSequence))]
        class Matter_DepositSeq { static void Postfix() => Safe("Matter_DepositSeq", () => Log("Deposit sequence")); }

        // ------------------------------------------------------------------
        // 5f) CRAFTING (hold-to-craft progress + fabricator effect)
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(CraftingMenu), nameof(CraftingMenu.EnterCrafting))]
        class Craft_Enter { static void Postfix() => Safe("Craft_Enter", () => Log("Crafting started")); }

        [HarmonyPatch(typeof(CraftingMenu), nameof(CraftingMenu.OnEffectProgress))]
        class Craft_Progress { static void Postfix(float obj) => Safe("Craft_Progress", () => LogThrottled("craftfx", $"Fabricator progress {obj:0.00}")); }

        [HarmonyPatch(typeof(CraftingMenu), nameof(CraftingMenu.OnEffectComplete))]
        class Craft_Complete { static void Postfix() => Safe("Craft_Complete", () => Log("Fabricator complete")); }

        [HarmonyPatch(typeof(FabricatorEffect), nameof(FabricatorEffect.Play))]
        class Fab_Play { static void Postfix() => Safe("Fab_Play", () => Log("FabricatorEffect.Play")); }

        // Holding the craft button: lerp goes 0..1, Finish = crafted
        [HarmonyPatch(typeof(RecipeDisplay), nameof(RecipeDisplay.UpdateCraftLerp))]
        class Craft_Hold { static void Postfix(float lerp) => Safe("Craft_Hold", () => LogThrottled("crafthold", $"Craft hold {lerp:0.00}")); }

        [HarmonyPatch(typeof(RecipeDisplay), nameof(RecipeDisplay.FinishCraftLerp))]
        class Craft_HoldDone { static void Postfix() => Safe("Craft_HoldDone", () => Log("Craft hold finished")); }

        [HarmonyPatch(typeof(Tooltip), nameof(Tooltip.PlayCraftFlash))]
        class Craft_Flash { static void Postfix() => Safe("Craft_Flash", () => Log("Tooltip craft flash")); }

        // ------------------------------------------------------------------
        // 5g) EXTRACTION / TELEPORT BACK TO THE SHIP
        // ------------------------------------------------------------------
        // TeleportEffect even has its own TeleportHaptics coroutine -> very likely the beam-out
        [HarmonyPatch(typeof(TeleportEffect), nameof(TeleportEffect.Play))]
        class Tele_Play { static void Postfix() => Safe("Tele_Play", () => Log("TeleportEffect.Play")); }

        [HarmonyPatch(typeof(TeleportEffect), nameof(TeleportEffect.PlayAll))]
        class Tele_PlayAll { static void Postfix() => Safe("Tele_PlayAll", () => Log("TeleportEffect.PlayAll")); }

        [HarmonyPatch(typeof(AnomalyPortal), nameof(AnomalyPortal.OnEnter))]
        class Portal_Enter { static void Postfix() => Safe("Portal_Enter", () => Log("AnomalyPortal enter")); }

        [HarmonyPatch(typeof(AnomalyPortal), nameof(AnomalyPortal.SendPlayerHome))]
        class Portal_Home { static void Postfix() => Safe("Portal_Home", () => Log("AnomalyPortal SendPlayerHome")); }

        [HarmonyPatch(typeof(AnomalyPortal), nameof(AnomalyPortal.StartPortalTravelLoop))]
        class Portal_Travel { static void Postfix() => Safe("Portal_Travel", () => Log("AnomalyPortal travel loop")); }

        [HarmonyPatch(typeof(WarpSpeed), nameof(WarpSpeed.Play))]
        class Warp_Play { static void Postfix() => Safe("Warp_Play", () => Log("WarpSpeed.Play")); }

        [HarmonyPatch(typeof(Locom), nameof(Locom.TeleportLocom))]
        class Locom_Teleport { static void Postfix(Vector3 pos) => Safe("Locom_Teleport", () => Log($"Locom.TeleportLocom {pos}")); }

        // ------------------------------------------------------------------
        // 6) MOVEMENT: LocomAudio picks jump/land sounds exactly when they happen
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(LocomAudio), nameof(LocomAudio.GetLandSound))]
        class Move_Land { static void Postfix() => Safe("Move_Land", () => Log("Land")); }

        [HarmonyPatch(typeof(LocomAudio), nameof(LocomAudio.GetJumpSound))]
        class Move_Jump { static void Postfix() => Safe("Move_Jump", () => Log("Jump")); }

        [HarmonyPatch(typeof(Locom), nameof(Locom.UseEnergy))]
        class Move_Energy { static void Postfix(float amount) => Safe("Move_Energy", () => { /* very chatty: jetpack/dash energy use */ }); }
    }
}