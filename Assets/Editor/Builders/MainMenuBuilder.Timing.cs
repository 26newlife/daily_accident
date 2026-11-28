using System.IO;
using GameCore;
using UnityEditor;
using UnityEngine;

namespace GameUI.EditorTools
{
    /// <summary>
    /// 플레이 템포 설정(GameTimingConfig) 에셋 생성/연결. 이미 있으면 사용자가 고친 값을 그대로 둔다.
    /// 씬 빌더(BuildSystems)가 GameClock 에 이 에셋을 연결하고, 개발용 타이밍 오버레이(F9)를 붙인다.
    /// </summary>
    public static partial class MainMenuBuilder
    {
        private const string TimingConfigPath = "Assets/Core/Data/GameTimingConfig.asset";

        private static GameTimingConfig EnsureTimingConfig()
        {
            EnsureFolder("Assets/Core/Data");
            var cfg = AssetDatabase.LoadAssetAtPath<GameTimingConfig>(TimingConfigPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<GameTimingConfig>();   // 필드 초기값 = 약 7분 템포 기본값
                AssetDatabase.CreateAsset(cfg, TimingConfigPath);
                AssetDatabase.SaveAssets();
            }
            return cfg;
        }

        /// <summary>GameClock 에 설정을 연결하고 F9 오버레이를 붙인다</summary>
        private static void WireTiming(GameObject systemsRoot, GameClock clock)
        {
            var so = SO(clock);
            so.FindProperty("timing").objectReferenceValue = EnsureTimingConfig();
            so.ApplyModifiedPropertiesWithoutUndo();
            if (systemsRoot.GetComponent<TimingOverlay>() == null) systemsRoot.AddComponent<TimingOverlay>();
        }

        private const string ElevatorConfigPath = "Assets/Scenarios/S03_ApartmentFire/Data/ElevatorHazardConfig.asset";
        private const string ElevatorBaseConfigPath = "Assets/House/Data/ElevatorConfig.asset";

        /// <summary>엘리베이터 연결: 집의 ElevatorController(정상 작동)는 Systems 에, 시나리오 3 위험 규칙(ElevatorHazardSystem)은 시나리오 시스템에 둔다. 에셋은 이미 있으면 사용자가 고친 값을 그대로 둔다</summary>
        private static void WireElevator(GameObject systemsRoot)
        {
            EnsureFolder("Assets/House/Data");
            EnsureFolder("Assets/Scenarios/S03_ApartmentFire/Data");
            var baseCfg = AssetDatabase.LoadAssetAtPath<GameGameplay.ElevatorConfig>(ElevatorBaseConfigPath);
            if (baseCfg == null)
            {
                if (File.Exists(ElevatorBaseConfigPath)) AssetDatabase.DeleteAsset(ElevatorBaseConfigPath);
                baseCfg = ScriptableObject.CreateInstance<GameGameplay.ElevatorConfig>();
                AssetDatabase.CreateAsset(baseCfg, ElevatorBaseConfigPath);
            }
            var hazardCfg = AssetDatabase.LoadAssetAtPath<GameGameplay.ElevatorHazardConfig>(ElevatorConfigPath);
            if (hazardCfg == null)
            {
                if (File.Exists(ElevatorConfigPath)) AssetDatabase.DeleteAsset(ElevatorConfigPath);
                hazardCfg = ScriptableObject.CreateInstance<GameGameplay.ElevatorHazardConfig>();
                AssetDatabase.CreateAsset(hazardCfg, ElevatorConfigPath);
            }
            AssetDatabase.SaveAssets();

            var ctl = systemsRoot.AddComponent<GameGameplay.ElevatorController>();
            var cso = SO(ctl);
            cso.FindProperty("config").objectReferenceValue = baseCfg;
            cso.FindProperty("cabin").objectReferenceValue = elev.cabin;
            cso.FindProperty("exteriorDoor").objectReferenceValue = Obj<GameGameplay.ElevatorInteractable>("elevator_door");
            cso.FindProperty("outsideStand").objectReferenceValue = elev.outsideStand;
            cso.FindProperty("dingAudio").objectReferenceValue = ElevClip(AddAudioUnder(systemsRoot.transform, "ElevatorDing"), ElevSynth + "elevator_ding.wav", false, 0.8f);
            cso.FindProperty("motorAudio").objectReferenceValue = ElevClip(AddAudioUnder(systemsRoot.transform, "ElevatorMotor"), ElevDir + "elev_motor_loop.wav", true, 0.45f);
            cso.FindProperty("alarmAudio").objectReferenceValue = ElevClip(AddAudioUnder(systemsRoot.transform, "ElevatorAlarm"), ElevDir + "elev_alarm.wav", false, 0.7f);
            cso.FindProperty("buttonAudio").objectReferenceValue = ElevClip(AddAudioUnder(systemsRoot.transform, "ElevatorButton"), ElevSynth + "button_click.wav", false, 0.7f);
            cso.FindProperty("denyAudio").objectReferenceValue = ElevClip(AddAudioUnder(systemsRoot.transform, "ElevatorDeny"), ElevDir + "elev_deny.wav", false, 0.6f);
            cso.ApplyModifiedPropertiesWithoutUndo();

            var hz = scenarioSystemsRoot.gameObject.AddComponent<GameGameplay.ElevatorHazardSystem>();
            var hso = SO(hz);
            hso.FindProperty("config").objectReferenceValue = hazardCfg;
            hso.FindProperty("fireball").objectReferenceValue = elev.fireball;
            hso.FindProperty("leakSmoke").objectReferenceValue = elev.leakSmoke;
            hso.FindProperty("blastFire").objectReferenceValue = elev.blastFire;
            hso.FindProperty("cabinZone").objectReferenceValue = elev.zone;
            hso.FindProperty("popAudio").objectReferenceValue = ElevClip(AddAudioUnder(scenarioSystemsRoot, "ElevatorPop"), ElevDir + "elev_jolt.wav", false, 1f);
            hso.FindProperty("smokeAudio").objectReferenceValue = ElevClip(AddAudioUnder(scenarioSystemsRoot, "ElevatorSmoke"), ElevDir + "elev_smoke_loop.wav", true, 0.6f);
            hso.FindProperty("coughAudio").objectReferenceValue = ElevClip(AddAudioUnder(scenarioSystemsRoot, "ElevatorCough"), ElevDir + "elev_cough.wav", false, 0.9f);
            hso.FindProperty("strainAudio").objectReferenceValue = ElevClip(AddAudioUnder(scenarioSystemsRoot, "ElevatorStrain"), ElevDir + "elev_strain.wav", false, 0.8f);
            hso.FindProperty("settleAudio").objectReferenceValue = ElevClip(AddAudioUnder(scenarioSystemsRoot, "ElevatorSettle"), ElevDir + "elev_settle_creak.wav", false, 0.6f);
            hso.FindProperty("fireWarnAudio").objectReferenceValue = ElevClip(AddAudioUnder(scenarioSystemsRoot, "ElevatorFireWarn"), ElevDir + "elev_fire_warn_loop.wav", true, 0.7f);
            hso.ApplyModifiedPropertiesWithoutUndo();
        }

        private const string ElevDir = "Assets/Scenarios/S03_ApartmentFire/Audio/";
        private const string ElevSynth = "Assets/_Project/Audio/Synth/";

        /// <summary>엘리베이터 소리 슬롯에 클립을 연결한다 (씬을 새로 만들 때마다 여기서 다시 연결되므로 빌더가 덮어써도 유지된다)</summary>
        private static AudioSource ElevClip(AudioSource a, string path, bool loop, float volume)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            a.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (a.clip == null) Debug.LogWarning("[Builder] 엘리베이터 소리 클립을 찾지 못했습니다: " + path);
            a.loop = loop; a.volume = volume;
            return a;
        }

        [MenuItem("Tools/GameUI/Reset Game Timing Config (7-minute defaults)")]
        private static void ResetTimingConfig()
        {
            if (!EditorUtility.DisplayDialog("Game Timing Config", "Assets/Data/GameTimingConfig.asset 을 약 7분 템포 기본값으로 되돌립니다. 직접 고친 값은 사라집니다. 계속할까요?", "되돌리기", "취소")) return;
            AssetDatabase.DeleteAsset(TimingConfigPath);
            Selection.activeObject = EnsureTimingConfig();
        }
    }
}
