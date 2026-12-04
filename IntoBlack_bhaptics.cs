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

namespace IntoBlack_bhaptics
{
    public class IntoBlack_bhaptics : MelonMod
    {
        public static TactsuitVR tactsuitVr = null!;

        public override void OnInitializeMelon()
        {
            tactsuitVr = new TactsuitVR();
            tactsuitVr.PlaybackHaptics("HeartBeat");
        }

    }
        internal static class Hooks
    {
        static TactsuitVR Suit => IntoBlack_bhaptics.tactsuitVr;
        static void Log(string s) => MelonLogger.Msg("[hook] " + s);

        // ------------------------------------------------------------------
        // 0) DISCOVERY: the game's own controller / PSVR2-headset haptics.
        //    Play a session with these on and you get a list of every haptic
        //    "event" the developers already defined. PlayCurve(string) is especially
        //    useful because the curve names come from game data and aren't in the DLL.
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(Haptics), nameof(Haptics.PlayCurve), new[] { typeof(string), typeof(bool) })]
        class Disc_PlayCurve { static void Postfix(string name, bool onLeft) => Log($"Haptics.PlayCurve '{name}' left={onLeft}"); }

        [HarmonyPatch(typeof(Haptics), nameof(Haptics.Pulse), new[] { typeof(PulseType), typeof(bool) })]
        class Disc_PulseType { static void Postfix(PulseType type, bool onLeft) => Log($"Haptics.Pulse {type} left={onLeft}"); }

        [HarmonyPatch(typeof(Haptics), nameof(Haptics.Pulse), new[] { typeof(HapticPulse), typeof(bool) })]
        class Disc_PulseStruct { static void Postfix(HapticPulse pulse, bool onLeft) => Log($"Haptics.Pulse amp={pulse.amplitude} dur={pulse.duration} left={onLeft}"); }

        [HarmonyPatch(typeof(Haptics), nameof(Haptics.PulseHMD), new[] { typeof(float), typeof(float) })]
        class Disc_PulseHMD { static void Postfix(float amplitude, float duration) => Log($"Haptics.PulseHMD amp={amplitude} dur={duration}"); }

        // ------------------------------------------------------------------
        // 1) RECOIL
        // ------------------------------------------------------------------
        // The game calls HandRecoil.ApplyRecoil from GunShootRecoilView.ApplyRecoil, which makes it a good fallback if OnShoot doesn't fire.
        [HarmonyPatch(typeof(HandRecoil), nameof(HandRecoil.ApplyRecoil))]
        class Recoil_Hand
        {
            static void Postfix(HandRecoil __instance, float force)
            {
                // Find the hand that owns this HandRecoil (WepHandBhv.recoil points to it)
                bool isLeft = WepHandBhv.left != null && WepHandBhv.left.recoil == __instance;
                Log($"HandRecoil.ApplyRecoil left={isLeft} force={force}");
                Suit.GunRecoil(!isLeft);
            }
        }

        // Grenade launcher: the explosion is a separate event
        [HarmonyPatch(typeof(GunShootLauncherView), nameof(GunShootLauncherView.OnExplode))]
        class Launcher_Explode { static void Postfix() { Log("Launcher explode"); /* distance check → "ExplosionBelly"? */ } }

        // ------------------------------------------------------------------
        // 2) RELOAD / CHARGE
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(GunAmmoBatteryBhv), nameof(GunAmmoBatteryBhv.Reload))]
        class Reload_Start
        {
            static void Postfix(GunAmmoBatteryBhv __instance)
            {
                var hand = __instance.wepLink?.hand;
                if (hand == null || !hand.player.IsLocalPlayer) return;
                Log($"Reload start left={hand.isLeft}");
            }
        }

        [HarmonyPatch(typeof(GunAmmoBatteryBhv), nameof(GunAmmoBatteryBhv.FinishReloading))]
        class Reload_Finish { static void Postfix(bool fast) => Log($"Reload finished fast={fast}"); } // "fast" = active-reload window hit

        // ------------------------------------------------------------------
        // 3) GETTING HIT / SHIELD / LOW HEALTH / DEATH
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth._ApplyDamage))]
        class Player_Damage
        {
            static void Postfix(PlayerHealth __instance, HitData data)
            {
                if (__instance != PlayerHealth._local) return;
                float angle = HitAngle(__instance, data.dir);
                Log($"Damage {data.damage} ammo={data.ammo} crit={(bool)data.critical} angle={angle} hp={PlayerHealth.HealthNorm}");
                Suit.PlayBackHit("BulletHit", angle, 0f);
                CheckLowHealth(__instance);
            }
        }

        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.Heal))]
        class Player_Heal { static void Postfix(PlayerHealth __instance) { if (__instance != PlayerHealth._local) return; Log("Heal"); CheckLowHealth(__instance); } }

        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.AddShield))]
        class Player_Shield { static void Postfix(PlayerHealth __instance) { if (__instance == PlayerHealth._local) Log("AddShield"); } }

        [HarmonyPatch(typeof(DeathHandler), nameof(DeathHandler.HandleLocalClientDeath))]
        class Player_Death { static void Postfix() { Log("Local death"); Suit.StopAllHapticFeedback(); } }

        [HarmonyPatch(typeof(DeathHandler), nameof(DeathHandler.HandleLocalClientRevive))]
        class Player_Revive { static void Postfix() => Log("Local revive"); }

        static void CheckLowHealth(PlayerHealth h)
        {
            if (!h.IsDead && PlayerHealth.HealthNorm < 0.25f) Suit.StartHeartBeat();
            else Suit.StopHeartBeat();
        }

        // Converts the hit direction into the xz angle that PlayBackHit expects (0 = front, clockwise)
        static float HitAngle(PlayerHealth h, Vector3 hitDir)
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
            static void Postfix(WepHandBhv __instance, ToolType tool, bool instant)
            {
                if (__instance.player == null || !__instance.player.IsLocalPlayer || instant) return;
                Log($"Select {tool} left={__instance.isLeft}");  // ToolType.None == holstered/empty hand
            }
        }

        // ------------------------------------------------------------------
        // 5) RESOURCES / MINING / LOOT
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(MatterStorage), nameof(MatterStorage.Collect))]
        class Matter_Collect { static void Postfix(int elementId, int amount) => Log($"Collect element={elementId} amount={amount}"); }

        [HarmonyPatch(typeof(MatterStorage), nameof(MatterStorage.Deposit))]
        class Matter_Deposit { static void Postfix() => Log("Deposit suit matter"); }

        [HarmonyPatch(typeof(ImpactHammer), nameof(ImpactHammer.OnHit))]
        class Hammer_Hit
        {
            static void Postfix(ImpactHammer __instance, Collision collision, bool thrown)
            {
                var hand = __instance.wepLink?.hand;
                if (hand == null || !hand.player.IsLocalPlayer || thrown) return;
                Log($"Hammer hit left={hand.isLeft} v={collision.relativeVelocity.magnitude}");
            }
        }

        [HarmonyPatch(typeof(Chest), nameof(Chest.Open))]
        class Chest_Open { static void Postfix() => Log("Chest open"); }

        // ------------------------------------------------------------------
        // 6) MOVEMENT: LocomAudio picks jump/land sounds exactly when they happen
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(LocomAudio), nameof(LocomAudio.GetLandSound))]
        class Move_Land { static void Postfix() => Log("Land"); }

        [HarmonyPatch(typeof(LocomAudio), nameof(LocomAudio.GetJumpSound))]
        class Move_Jump { static void Postfix() => Log("Jump"); }

        [HarmonyPatch(typeof(Locom), nameof(Locom.UseEnergy))]
        class Move_Energy { static void Postfix(float amount) { /* very chatty: jetpack/dash energy use */ } }
    }
}