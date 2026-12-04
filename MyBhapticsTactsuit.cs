using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Resources;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bhaptics.SDK2;
using MelonLoader;

namespace MyBhapticsTactsuit
{
    public class TactsuitVR
    {
        public bool suitDisabled = true;
        private static ManualResetEvent HeartBeat_mrse = new ManualResetEvent(false);


        public void HeartBeatFunc()
        {
            while (true)
            {
                HeartBeat_mrse.WaitOne();
                BhapticsSDK2.Play("HeartBeat".ToLower());
                Thread.Sleep(1000);
            }
        }

        public TactsuitVR()
        {
            LOG("Initializing suit");

            var res = BhapticsSDK2.Initialize("68b04c79eff137eeb9614f67", "GRNVscgiiRZdFoPfd0IY");

            suitDisabled = res != 0;
            LOG("Starting HeartBeat and NeckTingle thread... " + res);
            Thread HeartBeatThread = new Thread(HeartBeatFunc);
            HeartBeatThread.Start();
        }

        public void LOG(string logStr)
        {
            MelonLogger.Msg(logStr);
        }


        // Logs every event that is played. Repeats of the same event within 1 s (mining laser,
        // jetpack, ...) are not logged again, so loops show up once per second at most.
        public static bool LogEvents = false;
        private static readonly Dictionary<string, DateTime> _lastLogged = new Dictionary<string, DateTime>();
        private void LogEvent(string key, string details)
        {
            if (!LogEvents) return;
            var now = DateTime.Now;
            lock (_lastLogged)
            {
                if (_lastLogged.TryGetValue(key, out var last) && (now - last).TotalSeconds < 1.0) return;
                _lastLogged[key] = now;
            }
            LOG($"[bhaptics] {key}{details}");
        }

        public void PlaybackHaptics(String key, float intensity = 1.0f, float duration = 1.0f)
        {
            LogEvent(key.ToLower(), $" intensity={intensity:0.00}");
            BhapticsSDK2.Play(key.ToLower(), intensity, duration, 0f, 0f);
        }

        public void PlayBackHit(String key, float xzAngle, float yShift)
        {
            // two parameters can be given to the pattern to move it on the vest:
            // 1. An angle in degrees [0, 360] to turn the pattern to the left
            // 2. A shift [-0.5, 0.5] in y-direction (up and down) to move it up or down
            LogEvent(key.ToLower(), $" angle={xzAngle:0} shift={yShift:0.00}");
            BhapticsSDK2.Play(key.ToLower(), 1f, 1f, xzAngle, yShift);
        }

        // One portal event per side ("recoil_l" / "recoil_r") that drives all devices
        public void GunRecoil(bool isRightHand, float intensity = 1.0f, bool twoHanded = false)
        {
            PlaybackHaptics(isRightHand ? "Recoil_R" : "Recoil_L", intensity);
            if (twoHanded) PlaybackHaptics(isRightHand ? "Recoil_L" : "Recoil_R", intensity);
        }

        public void CastSpell(bool isRightHand, float intensity = 1.0f)
        {
            float duration = 1.0f;
            string postfix = "_L";
            if (isRightHand) { postfix = "_R"; }

            string keyHand = "SpellHand" + postfix;
            string keyArm = "SpellArm" + postfix;
            string keyVest = "SpellVest" + postfix;

            BhapticsSDK2.Play(keyHand.ToLower(), intensity, duration, 0f, 0f);
            BhapticsSDK2.Play(keyArm.ToLower(), intensity, duration, 0f, 0f);
            BhapticsSDK2.Play(keyVest.ToLower(), intensity, duration, 0f, 0f);
        }

        public void ShootBow(bool isRightHand, float intensity = 1.0f)
        {
            float duration = 1.0f;
            string postfix = "_L";
            if (isRightHand) { postfix = "_R"; }

            string keyVest = "ShootBow" + postfix;

            BhapticsSDK2.Play(keyVest.ToLower(), intensity, duration, 0f, 0f);
        }


        // One portal event per side ("melee_l" / "melee_r") that drives all devices
        public void MeleeHit(bool isRightHand, float intensity = 1.0f)
        {
            PlaybackHaptics(isRightHand ? "Melee_R" : "Melee_L", intensity);
        }

        public void HeadShot(float hitAngle)
        {
            if (BhapticsSDK2.IsDeviceConnected(PositionType.Head))
            {
                if ((hitAngle < 45f) | (hitAngle > 315f)) { PlaybackHaptics("Headshot_F"); }
                if ((hitAngle > 45f) && (hitAngle < 135f)) { PlaybackHaptics("Headshot_L"); }
                if ((hitAngle > 135f) && (hitAngle < 225f)) { PlaybackHaptics("Headshot_B"); }
                if ((hitAngle > 225f) && (hitAngle < 315f)) { PlaybackHaptics("Headshot_R"); }
            }
            else { PlayBackHit("BulletHit", hitAngle, 0.5f); }
        }

        public void FootStep(bool isRightFoot)
        {
            if (!BhapticsSDK2.IsDeviceConnected(PositionType.FootL)) { return; }
            string postfix = "_L";
            if (isRightFoot) { postfix = "_R"; }
            string key = "FootStep" + postfix;
            PlaybackHaptics(key);
        }

        private bool _heartBeatOn;
        public void StartHeartBeat()
        {
            if (!_heartBeatOn && LogEvents) LOG("[bhaptics] heartbeat loop started");
            _heartBeatOn = true;
            HeartBeat_mrse.Set();
        }

        public void StopHeartBeat()
        {
            if (_heartBeatOn && LogEvents) LOG("[bhaptics] heartbeat loop stopped");
            _heartBeatOn = false;
            HeartBeat_mrse.Reset();
        }

        public bool IsPlaying(String effect)
        {
            return BhapticsSDK2.IsPlaying(effect.ToLower());
        }

        public void StopHapticFeedback(String effect)
        {
            BhapticsSDK2.Stop(effect.ToLower());
        }

        public void StopAllHapticFeedback()
        {
            StopThreads();
            BhapticsSDK2.StopAll();
        }

        public void StopThreads()
        {
            StopHeartBeat();
        }


    }
}