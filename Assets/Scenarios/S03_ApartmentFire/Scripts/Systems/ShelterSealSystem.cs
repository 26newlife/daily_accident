using GameCore;
using UnityEngine;

namespace GameGameplay
{
    /// <summary>
    /// 대피공간(zone_shelter) 연기 유입 계산 (항상 활성).
    ///   원천 연기 = 집 전체 연기 / 거실 연기 중 큰 값
    ///   유입 비율 = 방화문 열림 → 1.0 / 닫힘 → Lerp(shelterUnsealedLeak, shelterSealedLeak, 4면 평균 밀봉률)
    ///   창문을 열면 신선한 공기로 체감 연기가 shelterWindowFactor 배로 줄어든다.
    /// 유독가스 (화재가 난 뒤, 구역 gas 값 → GasScreenEffect 가 어지러움·노란 비네트로 표현):
    ///   원천 = max(원천 연기, shelterGasSourceFloor) / 방화문 열림 → 그대로 들어온다 (어지러움)
    ///   방화문 닫힘 → shelterUnsealedGasLeak × (막지 않은 면 수 / 4). 4면을 다 막으면 0
    ///   대피공간 안에서는 가스 농도 × shelterGasDrainPerSecond 만큼 호흡기가 추가로 닳는다 (안 막을수록 빨리 닳는다).
    /// 대피공간 구역은 격리(isolated)되어 안에서는 집 전체 연기를 무시하고 이 값만 체감한다.
    /// 호흡기가 0 이 되면 ShelterSmoke 사망(교육 피드백: 문틈을 막고 환기하라).
    /// </summary>
    public class ShelterSealSystem : MonoBehaviour
    {
        [SerializeField] private HazardZone shelterZone;
        [SerializeField] private ToggleInteractable fireDoor;
        [SerializeField] private ToggleInteractable window;
        [SerializeField] private SealPoint[] sealPoints;
        [SerializeField] private string sourceZoneId = EvacKeys.ZoneLiving;
        [SerializeField, Min(0.001f)] private float risePerSecond = 0.04f;
        [SerializeField, Min(0.001f)] private float fallPerSecond = 0.07f;

        public static ShelterSealSystem Instance { get; private set; }
        public float SealRatio { get; private set; }
        public float TargetSmoke { get; private set; }
        public bool DoorClosed => fireDoor != null && !fireDoor.IsOn;
        public bool WindowOpen => window != null && window.IsOn;
        public int SealedSides { get; private set; }

        public int TapeSides { get; private set; }
        public int TowelSides { get; private set; }

        /// <summary>
        /// 고가사다리차 출동 조건 (고정 규칙): 대피공간 방화문 닫힘 + 문틈을 젖은 수건 2면·청테이프 2면으로 막음 + 대피공간 창문 열림 + 119 신고.
        /// 복도에 나갔었는지는 따지지 않는다.
        /// </summary>
        public bool LadderReady => DoorClosed && WindowOpen && SealedSides >= 4 && TapeSides >= 2 && TowelSides >= 2
                                   && Call119Controller.Instance != null && Call119Controller.Instance.HasCalled;

        /// <summary>플레이어가 대피공간 안에서 고가사다리차 구조 조건을 모두 갖췄는가 (Act 2·3 이 단축 판정에 쓴다)</summary>
        public static bool PlayerReadyInShelter()
        {
            return Instance != null && Instance.LadderReady && PlayerInside();
        }

        private float current, currentGas;
        private PlayerVitals vitals;

        public float TargetGas { get; private set; }
        public float GasLevel => currentGas;

        private void Awake() { Instance = this; }
        private void OnDestroy() { if (Instance == this) Instance = null; }

        private void Start()
        {
            if (shelterZone != null) shelterZone.Isolated = true;
        }

        private void Update()
        {
            if (GameFlow.GameplayBlocked || shelterZone == null) return;
            GameTimingConfig t = GameTimingConfig.Current;

            float sum = 0f;
            int sealedSides = 0, tapeSides = 0, towelSides = 0;
            if (sealPoints != null && sealPoints.Length > 0)
            {
                foreach (SealPoint s in sealPoints)
                {
                    if (s == null) continue;
                    sum += s.SealRatio;
                    if (s.SealRatio > 0f) sealedSides++;
                    if (s.UsedTape) tapeSides++;
                    if (s.UsedTowel) towelSides++;
                }
                SealRatio = sum / sealPoints.Length;
            }
            SealedSides = sealedSides;
            TapeSides = tapeSides;
            TowelSides = towelSides;

            HazardManager hz = HazardManager.Instance;
            float source = 0f;
            if (hz != null)
            {
                HazardZone living = hz.FindZone(sourceZoneId);
                source = Mathf.Max(hz.SmokeLevel, living != null ? living.SmokeLevel : 0f);
            }

            float leak = DoorClosed ? Mathf.Lerp(t.shelterUnsealedLeak, t.shelterSealedLeak, SealRatio) : 1f;
            float window01 = WindowOpen ? t.shelterWindowFactor : 1f;
            TargetSmoke = Mathf.Clamp01(source * leak * window01);

            current = Mathf.MoveTowards(current, TargetSmoke, (TargetSmoke > current ? risePerSecond : fallPerSecond) * Time.deltaTime);
            shelterZone.SetSmoke(current);

            // 유독가스: 화재가 시작된 뒤에만. 방화문을 열어 두면 그대로, 닫았으면 막지 않은 문틈 수만큼 새어 든다
            bool fire = ScenarioFlags.GetBool(ElevatorHazardSystem.FireModeFlag);
            float gasSource = fire ? Mathf.Max(source, t.shelterGasSourceFloor) : 0f;
            int sides = sealPoints != null && sealPoints.Length > 0 ? sealPoints.Length : 4;
            float open01 = 1f - Mathf.Clamp01(SealedSides / (float)sides);
            float gasLeak = DoorClosed ? t.shelterUnsealedGasLeak * open01 : 1f;
            TargetGas = Mathf.Clamp01(gasSource * gasLeak);
            currentGas = Mathf.MoveTowards(currentGas, TargetGas, (TargetGas > currentGas ? risePerSecond * 2.5f : fallPerSecond * 1.5f) * Time.deltaTime);
            shelterZone.SetGas(currentGas);

            // 가스를 마시면 호흡기가 추가로 닳는다
            if (currentGas > 0.02f && !GameFlow.IsEnded && PlayerInside())
            {
                if (vitals == null) vitals = FindFirstObjectByType<PlayerVitals>();
                if (vitals != null && !vitals.IsDead) vitals.Modify(-currentGas * t.shelterGasDrainPerSecond * Time.deltaTime);
            }
        }

        private static bool PlayerInside()
        {
            HazardManager hz = HazardManager.Instance;
            if (hz == null) return false;
            foreach (HazardZone z in hz.PlayerZones) if (z != null && z.ZoneId == EvacKeys.ZoneShelter) return true;
            return false;
        }
    }
}
