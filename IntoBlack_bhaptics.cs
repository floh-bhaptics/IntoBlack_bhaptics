using HarmonyLib;
using Il2Cpp;
using Il2CppGameplay.Weapons;
using MelonLoader;
using MyBhapticsTactsuit;

[assembly: MelonInfo(typeof(IntoBlack_bhaptics.IntoBlack_bhaptics), "IntoBlack_bhaptics", "1.0.0", "Florian Fahrenberger")]
[assembly: MelonGame("The Binary Mill", "Into Black")]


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

        [HarmonyPatch(typeof(GunShootRecoilView), "OnShoot", new Type[] {  })]
        public class bhaptics_GunShoot
        {
            [HarmonyPostfix]
            public static void Postfix(GunShootRecoilView __instance)
            {
                if (!__instance._entity.isLocalPlayer) return;
                bool isRightHand = !__instance.wepLink.hand.isLeft;
                tactsuitVr.GunRecoil(isRightHand);
            }
        }


    }
}
