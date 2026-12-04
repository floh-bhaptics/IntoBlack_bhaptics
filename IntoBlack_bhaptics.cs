using HarmonyLib;
using Il2Cpp;                                 // PlayerHealth, WepHandBhv, DeathHandler, HandRecoil, Locom, Chest, ItemOrb, TeleportEffect, WarpSpeed
using Il2CppGameplay.Weapons;                 // GunAmmoBatteryBhv, GunShootLightFlareBhv, WepHandLink
using Il2CppGameplay.Storage;                 // MatterStorage
using Il2CppGameplay.Collection.Mining;       // ImpactHammer
using Il2CppInputs.MiningLaser;               // MiningLaserView
using Il2CppUI.Menus.Crafting;                // CraftingMenu, RecipeDisplay
using Il2CppItems;                            // ToolType
using Il2CppTBM.AI;                           // HitData, AmmoType
using MelonLoader;
using MyBhapticsTactsuit;
using UnityEngine;
using AnomalyPortal = Il2CppGameplay.Anomaly.AnomalyPortal.AnomalyPortal;

[assembly: MelonInfo(typeof(IntoBlack_bhaptics.IntoBlack_bhaptics), "IntoBlack_bhaptics", "1.0.0", "Florian Fahrenberger")]
[assembly: MelonGame("The Binary Mill", "Into Black")]
// Patching during the boot scenes (XRInit, FMODLoad) crashes the game, so we call PatchAll ourselves later.
[assembly: HarmonyDontPatchAll]

namespace IntoBlack_bhaptics
{
    public class IntoBlack_bhaptics : MelonMod
    {
        public static TactsuitVR tactsuitVr = null!;
        const int PatchAfterScenes = 2;   // 1 = XRInit, 2 = FMODLoad
        int _scenesLoaded;
        bool _patched;

        public override void OnInitializeMelon()
        {
            tactsuitVr = new TactsuitVR();
            tactsuitVr.PlaybackHaptics("HeartBeat");
        }

        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            if (_patched || ++_scenesLoaded < PatchAfterScenes) return;
            HarmonyInstance.PatchAll(typeof(IntoBlack_bhaptics).Assembly);
            _patched = true;
            LoggerInstance.Msg($"Hooks patched after scene '{sceneName}'");
        }

        public override void OnUpdate()
        {
            if (_patched) Hooks.Update();
        }
    }

    internal static class Hooks
    {
        static TactsuitVR Suit => IntoBlack_bhaptics.tactsuitVr;

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------
        static bool IsLocal(WepHandBhv? hand)
            => hand != null && hand.player != null && hand.player.IsLocalPlayer;

        static WepHandBhv? HandOf(WepHandLink? link) => link == null ? null : link.hand;

        static bool IsLocal(PlayerHealth? h)
        {
            var local = PlayerHealth._local;
            return h != null && local != null && h.Pointer == local.Pointer;
        }

        // Several game events fire in bursts (multiple contacts per swing, 3x Heal per syringe, ...)
        static readonly Dictionary<string, float> _cooldowns = new();
        static bool Cooldown(string key, float seconds)
        {
            float now = Time.realtimeSinceStartup;
            if (_cooldowns.TryGetValue(key, out float last) && now - last < seconds) return false;
            _cooldowns[key] = now;
            return true;
        }

        // For events that carry no player info (chests, orbs, teleports, portals): in co-op, only count
        // them when they happen right next to the local player's head.
        static bool NearLocalPlayer(Component? c, float maxDistance)
        {
            var head = GameCam.tf;
            if (c == null || head == null) return false;
            return Vector3.Distance(c.transform.position, head.position) <= maxDistance;
        }

        static string Side(bool isLeft) => isLeft ? "_L" : "_R";

        // 0 = front, clockwise, as PlayBackHit expects
        static float HitAngle(Vector3 hitDir)
        {
            var head = GameCam.tf;
            if (head == null || hitDir == Vector3.zero) return 0f;
            Vector3 from = -hitDir; from.y = 0;
            Vector3 fwd = head.forward; fwd.y = 0;
            return (Vector3.SignedAngle(fwd, from, Vector3.up) + 360f) % 360f;
        }

        static void CheckLowHealth(PlayerHealth h)
        {
            if (!h.IsDead && PlayerHealth.HealthNorm < 0.25f) Suit.StartHeartBeat();
            else Suit.StopHeartBeat();
        }

        // ------------------------------------------------------------------
        // Per-frame state: mining laser beam and movement (jump, land, jetpack)
        // ------------------------------------------------------------------
        static readonly float[] _laserSeen = new float[2];     // [0] = right, [1] = left
        static readonly bool[] _laserHitting = new bool[2];
        static bool _wasGrounded = true;
        static float _airborneSince;
        static float _lastVelY;
        static int _lastDoubleJumps;

        internal static void Update()
        {
            float now = Time.realtimeSinceStartup;

            // Mining laser: SetLaser runs every frame while the beam is drawn
            for (int i = 0; i < 2; i++)
            {
                if (now - _laserSeen[i] > 0.1f) continue;
                string side = Side(i == 1);
                // Patterns are 200 ms long and retriggered every 200 ms, so they chain into a continuous buzz
                if (Cooldown("laser" + i, 0.2f))
                    Suit.PlaybackHaptics((_laserHitting[i] ? "MiningLaserHit" : "MiningLaser") + side, _laserHitting[i] ? 1f : 0.5f);
            }

            var locom = LocalLocom();
            if (locom == null) return;

            // Jump: patching Locom.CheckForJump (ref Vector3 vel) broke player movement, so instead we watch
            // the player's velocity: a jump adds a large upward impulse within a single frame, a bump in
            // the floor doesn't. If the double jump counter changed in the same frame, it was a double jump.
            float velY = locom.Vel.y;
            int doubleJumps = locom.doubleJumps;
            float dVy = velY - _lastVelY;
            // Landing also produces a big upward change (falling speed -> 0), so the result must be clearly upward.
            if (dVy > 2.5f && velY > 2f && Cooldown("jump", 0.2f))
            {
                MelonLogger.Msg($"[jump] dVy={dVy:0.00} velY={velY:0.00} grounded={_wasGrounded} doubleJumps {_lastDoubleJumps}->{doubleJumps}");
                Suit.PlaybackHaptics(doubleJumps != _lastDoubleJumps ? "DoubleJump" : "Jump");
            }
            _lastVelY = velY;
            _lastDoubleJumps = doubleJumps;

            // Landing: there is no landing method for the player (LocomAudio.GetLandSound never fired),
            // so we watch the grounded state. Short air times (bumps in the floor) are ignored.
            bool grounded = locom.Grounded;
            if (grounded != _wasGrounded)
            {
                if (!grounded) _airborneSince = now;
                else
                {
                    float airTime = now - _airborneSince;
                    if (airTime > 0.4f) Suit.PlaybackHaptics("Landing", Mathf.Clamp(airTime / 1.5f, 0.4f, 1f));
                }
                _wasGrounded = grounded;
            }

            if (locom.Jetting && Cooldown("jet", 0.2f)) Suit.PlaybackHaptics("Jetpack");
        }

        static Locom? LocalLocom()
        {
            var health = PlayerHealth._local;
            var player = health == null ? null : health.player;
            return player == null ? null : player.locom;
        }

        // Mid-air dash (thumbstick click while airborne) uses energy; fired ~8x in the test run.
        // If a jetpack upgrade also drains energy through this, it is already covered by the cooldown + Jetting check.
        [HarmonyPatch(typeof(Locom), nameof(Locom.UseEnergy))]
        class Dash
        {
            static void Postfix(Locom __instance)
            {
                var local = LocalLocom();
                if (local == null || local.Pointer != __instance.Pointer || __instance.Jetting) return;
                if (Cooldown("dash", 0.3f)) Suit.PlaybackHaptics("Dash");
            }
        }

        // ------------------------------------------------------------------
        // Weapons
        // ------------------------------------------------------------------
        // Fires once per shot for pistol/shotgun (force 5 / 1.2 in the log)
        [HarmonyPatch(typeof(HandRecoil), nameof(HandRecoil.ApplyRecoil))]
        class Recoil
        {
            static void Postfix(HandRecoil __instance, float force)
            {
                // WepHandBhv.left/right are the local player's hands; recoil on any other hand is ignored
                var left = WepHandBhv.left;
                var right = WepHandBhv.right;
                var leftRecoil = left == null ? null : left.recoil;
                var rightRecoil = right == null ? null : right.recoil;
                bool isLeft = leftRecoil != null && leftRecoil.Pointer == __instance.Pointer;
                bool isRight = rightRecoil != null && rightRecoil.Pointer == __instance.Pointer;
                if (!isLeft && !isRight) return;
                Suit.GunRecoil(isRight, Mathf.Clamp(0.5f + force / 10f, 0.5f, 1f));
            }
        }

        // Torch light flares
        [HarmonyPatch(typeof(GunShootLightFlareBhv), nameof(GunShootLightFlareBhv.Shoot))]
        class FlareShot
        {
            static void Postfix(GunShootLightFlareBhv __instance)
            {
                var hand = HandOf(__instance.wepLink);
                if (IsLocal(hand)) Suit.GunRecoil(!hand!.isLeft, 0.4f);
            }
        }

        // GunAmmoBatteryBhv.Reload never fired, FinishReloading does
        [HarmonyPatch(typeof(GunAmmoBatteryBhv), nameof(GunAmmoBatteryBhv.FinishReloading))]
        class Reloaded
        {
            static void Postfix(GunAmmoBatteryBhv __instance, bool fast)
            {
                var hand = HandOf(__instance.wepLink);
                if (IsLocal(hand)) Suit.PlaybackHaptics("Reload" + Side(hand!.isLeft), fast ? 1f : 0.6f);
            }
        }

        // Holster (ToolType.None) / equip, only when the tool in that hand actually changes
        static readonly ToolType[] _lastTool = { ToolType.None, ToolType.None };
        [HarmonyPatch(typeof(WepHandBhv), nameof(WepHandBhv.Select))]
        class ToolSelect
        {
            static void Postfix(WepHandBhv __instance, ToolType tool, bool instant)
            {
                if (instant || !IsLocal(__instance)) return;
                int i = __instance.isLeft ? 1 : 0;
                if (_lastTool[i] == tool) return;
                _lastTool[i] = tool;
                Suit.PlaybackHaptics((tool == ToolType.None ? "Holster" : "Equip") + Side(__instance.isLeft));
            }
        }

        // ------------------------------------------------------------------
        // Player health
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth._ApplyDamage))]
        class Damage
        {
            static void Postfix(PlayerHealth __instance, HitData data)
            {
                if (!IsLocal(__instance)) return;
                // Explosions come without a direction (angle 0 in the log)
                if (data.ammo == AmmoType.Explosion || data.dir == Vector3.zero) Suit.PlaybackHaptics("Explosion");
                else Suit.PlayBackHit("BulletHit", HitAngle(data.dir), 0f);
                CheckLowHealth(__instance);
            }
        }

        // Fires 3x per health syringe
        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.Heal))]
        class Heal
        {
            static void Postfix(PlayerHealth __instance)
            {
                if (!IsLocal(__instance)) return;
                if (Cooldown("heal", 1f)) Suit.PlaybackHaptics("Healing");
                CheckLowHealth(__instance);
            }
        }

        // UNTESTED (no shield pickup in the test run)
        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.AddShield))]
        class Shield
        {
            static void Postfix(PlayerHealth __instance)
            {
                if (IsLocal(__instance) && Cooldown("shield", 1f)) Suit.PlaybackHaptics("ShieldUp");
            }
        }

        // UNTESTED (no death in the test run)
        [HarmonyPatch(typeof(DeathHandler), nameof(DeathHandler.HandleLocalClientDeath))]
        class Death
        {
            static void Postfix()
            {
                Suit.StopAllHapticFeedback();
                Suit.PlaybackHaptics("Death");
            }
        }

        // ------------------------------------------------------------------
        // Mining
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(MiningLaserView), nameof(MiningLaserView.SetLaser))]
        class MiningLaserBeam
        {
            // SetLaser runs every frame while the laser is equipped (aiming raycast), so check the networked Firing flag
            static readonly bool[] _wasFiring = new bool[2];
            static void Postfix(MiningLaserView __instance, bool didHit)
            {
                var hand = HandOf(__instance.wepLink);
                if (!IsLocal(hand)) return;
                int i = hand!.isLeft ? 1 : 0;
                var state = __instance.state;
                bool firing = state != null ? (bool)state.Firing : __instance.laserSoundPlaying;
                if (firing != _wasFiring[i])
                {
                    _wasFiring[i] = firing;
                    MelonLogger.Msg($"[laser] firing={firing} (state={(state != null ? ((bool)state.Firing).ToString() : "n/a")}, sound={__instance.laserSoundPlaying})");
                }
                if (!firing) return;
                _laserSeen[i] = Time.realtimeSinceStartup;
                _laserHitting[i] = didHit;
            }
        }

        // Pickaxe: several contacts per swing, velocities 5..45
        [HarmonyPatch(typeof(ImpactHammer), nameof(ImpactHammer.OnHit))]
        class PickaxeHit
        {
            static void Postfix(ImpactHammer __instance, Collision collision, bool thrown)
            {
                if (thrown) return;
                var hand = HandOf(__instance.wepLink);
                if (!IsLocal(hand) || !Cooldown("pickaxe", 0.25f)) return;
                float v = collision == null ? 10f : collision.relativeVelocity.magnitude;
                Suit.MeleeHit(!hand!.isLeft, Mathf.Clamp(v / 30f, 0.4f, 1f));
            }
        }

        // ------------------------------------------------------------------
        // Collecting / loot
        // ------------------------------------------------------------------
        // Fires per collected particle, so in bursts
        [HarmonyPatch(typeof(MatterStorage), nameof(MatterStorage.TryCollect))]
        class Collect
        {
            static void Postfix(bool __result, int collectingPlayerId)
            {
                if (!__result) return;
                var health = PlayerHealth._local;
                var player = health == null ? null : health.player;
                if (player == null || player.GetId() != collectingPlayerId) return;  // someone else collected it
                if (Cooldown("collect", 0.15f)) Suit.PlaybackHaptics("Collect");
            }
        }

        [HarmonyPatch(typeof(ItemOrb), nameof(ItemOrb.Collect))]
        class OrbCollect { static void Postfix(ItemOrb __instance) { if (NearLocalPlayer(__instance, 3f)) Suit.PlaybackHaptics("CollectOrb"); } }

        [HarmonyPatch(typeof(Chest), nameof(Chest.Open))]
        class ChestOpen { static void Postfix(Chest __instance) { if (NearLocalPlayer(__instance, 4f)) Suit.PlaybackHaptics("ChestOpen"); } }

        // Unloading the suit's matter on the ship after extraction
        [HarmonyPatch(typeof(MatterStorage), nameof(MatterStorage.Deposit))]
        class Deposit { static void Postfix() => Suit.PlaybackHaptics("Deposit"); }

        // ------------------------------------------------------------------
        // Crafting (UNTESTED: nothing was crafted in the test run)
        // ------------------------------------------------------------------
        [HarmonyPatch(typeof(RecipeDisplay), nameof(RecipeDisplay.FinishCraftLerp))]
        class CraftHoldDone { static void Postfix() { if (Cooldown("craft", 1f)) Suit.PlaybackHaptics("Crafted"); } }

        [HarmonyPatch(typeof(CraftingMenu), nameof(CraftingMenu.OnEffectComplete))]
        class CraftComplete { static void Postfix() { if (Cooldown("craft", 1f)) Suit.PlaybackHaptics("Crafted"); } }

        // ------------------------------------------------------------------
        // Teleports
        // ------------------------------------------------------------------
        // Beam down at mission start and beam back to the ship at extraction
        [HarmonyPatch(typeof(TeleportEffect), nameof(TeleportEffect.Play))]
        class Teleport { static void Postfix(TeleportEffect __instance) { if (NearLocalPlayer(__instance, 5f)) Suit.PlaybackHaptics("Teleport"); } }

        // Walking through a portal inside the anomaly realm (fired 6x in the test run)
        [HarmonyPatch(typeof(AnomalyPortal), nameof(AnomalyPortal.OnEnter))]
        class PortalEnter { static void Postfix(AnomalyPortal __instance) { if (NearLocalPlayer(__instance, 5f) && Cooldown("portalEnter", 1f)) Suit.PlaybackHaptics("AnomalyPortal"); } }

        // Jumping into an anomaly (fires twice)
        [HarmonyPatch(typeof(AnomalyPortal), nameof(AnomalyPortal.StartPortalTravelLoop))]
        class PortalTravel { static void Postfix() { if (Cooldown("portal", 2f)) Suit.PlaybackHaptics("PortalTravel"); } }

        // UNTESTED: probably the one-time story sequence
        [HarmonyPatch(typeof(WarpSpeed), nameof(WarpSpeed.Play))]
        class Warp { static void Postfix() => Suit.PlaybackHaptics("WarpSpeed"); }
    }
}