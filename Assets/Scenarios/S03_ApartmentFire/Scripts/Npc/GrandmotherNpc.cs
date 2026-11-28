using System.Collections.Generic;
using GameCore;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace GameGameplay
{
    /// <summary>할머니 NPC 상태</summary>
    public enum GrandmaState
    {
        Hidden = 0,           // 아직 등장 전
        PressingElevator = 1, // 엘리베이터 호출 버튼을 반복해서 누르는 중 (기침)
        Persuaded = 2,        // 설득 성공 — 그 자리에서 동행을 기다린다
        FollowingPlayer = 3,  // 플레이어 뒤를 따라 이동 (느리게)
        Panic = 4,            // 방치되어 엘리베이터에 타려고 한다
        Fallen = 5,           // (루트 B) 1003호 안에서 연기에 쓰러져 호흡이 곤란하다
        Rescued = 6,          // 구출 완료 (엔딩 직전)
        Dead = 7,             // 엘리베이터에 탑승했거나 연기로 쓰러짐 (비그래픽: 화면 밖 / 자막)
        AtHome = 8,           // 자기 집(1003호) 거실에 있다 (복도에 나오기 전. 칸막이를 일찍 부수고 들어와도 만날 수 있다)
        WalkingToWindow = 9,  // 가스 냄새 경고를 듣고 창문을 열러 간다 (이때 가까이 가면 "밀어버린다" 선택지가 뜬다)
        ReturningHome = 10,   // 창문을 연 뒤 자리로 돌아간다
    }

    /// <summary>
    /// 1003호 할머니 (NPC_Grandmother, 상호작용 id: npc_grandmother).
    /// 상태 머신: PressingElevator → Persuaded → FollowingPlayer / Panic → Dead / Rescued  (+ 루트 B 의 Fallen).
    /// 말을 걸면 선택지가 뜬다: "엘리베이터는 위험해요. 계단으로 가요"(설득), "젖은 수건 건네기", "함께 가요"(동행) 등.
    /// 위험한 선택(엘리베이터 버튼을 같이 눌러 보기)도 막지 않고 ElevatorHazardSystem 의 결과로 이어진다.
    /// 동행 중이거나 구출된 상태는 ScenarioFlags[FlagGrandmotherWith] 로 기록되어 히든 엔딩 판정에 쓰인다.
    /// </summary>
    public class GrandmotherNpc : NpcBase
    {
        [Header("할머니")]
        [SerializeField, Tooltip("호출 버튼을 누르는 팔 (위아래로 움직인다). 선택")] private Transform arm;
        [SerializeField, Tooltip("엘리베이터 문 앞 위치 (Panic 때 걸어가는 목적지). 비우면 현재 위치")] private Transform elevatorStandPoint;
        [SerializeField] private AudioSource buttonAudio;
        [SerializeField, Tooltip("1003호 안에서 지내는 자리 (Spawn_GrandmotherHome). 비우면 이름으로 찾는다")] private Transform homePoint;
        [SerializeField, Tooltip("가스 냄새 경고를 들으면 열러 가는 창문의 상호작용 id")] private string windowId = "u1003_balcony_window";
        [SerializeField, Tooltip("창문으로 가는 길에 열어야 하는 베란다 미닫이문의 상호작용 id")] private string balconyDoorId = "u1003_door_balcony";
        [SerializeField, Min(0.1f), Tooltip("창문까지 걷는 속도(m/s)")] private float windowWalkSpeed = 1.0f;
        [SerializeField, Min(0.1f), Tooltip("창문 앞에 서서 손잡이를 잡기까지(초)")] private float windowOpenSeconds = 1.6f;
        [SerializeField, Range(0.3f, 1f), Tooltip("등에 업었을 때 플레이어 이동 속도 배율")] private float carrySpeedMultiplier = 0.7f;

        [Header("대사")]
        [SerializeField] private string[] pressLines = { "왜 이렇게 안 오지… 엘리베이터가 안 와요.", "(딸깍, 딸깍) 아이고, 불이 났다는데 왜 안 오는 거야.", "콜록, 콜록… 빨리 내려가야 하는데." };
        [SerializeField] private string persuadedLine = "계단으로요? …알았어요. 같이 가요.";
        [SerializeField] private string towelThanksLine = "이걸 입에 대라고요? 고마워요, 젊은이.";
        [SerializeField] private string waitLine = "기다려줘요… 난 빨리 못 걸어요.";
        [SerializeField] private string panicLine = "안 되겠어, 저거라도 타야지!";
        [SerializeField] private string boardedMessage = "엘리베이터 문이 닫혔다. 잠시 뒤 기계가 멈추는 소리가 들렸다…";
        [SerializeField] private string fallenLine = "(숨이 가쁜 소리) 도와… 줘요…";
        [SerializeField] private string liftedLine = "고마워요… 여기서 나가요.";
        [SerializeField] private string collapsedMessage = "할머니가 연기에 의식을 잃고 쓰러졌다.";
        [SerializeField] private string windowOpenedLine = "휴, 이제 바람이 좀 통하네. 알려줘서 고마워요.";
        [SerializeField] private string carryLine = "아이고, 미안해요… 업혀도 될까요. 고마워요, 젊은이.";
        [SerializeField] private string pushedMessage = "할머니가 창문 밖으로 떨어졌다…";

        private float stateTime;
        private float nextPressAt;
        private float panicDeadline;
        private bool begun;
        private Vector3 corridorPos;
        private float corridorYaw;
        private bool warnedAboutGas;
        private bool carried;
        private float windowT;
        private bool windowOpenedByGrandma;
        private CharacterController playerBody;
        private GameObject carryHint;
        private const string PutDownKeyLabel = "G";

        /// <summary>플레이어 등에 업혀 이동 중인가</summary>
        public bool IsCarried => carried;
        /// <summary>플레이어가 창문 밖으로 밀어버렸는가</summary>
        public bool WasPushed { get; private set; }

        public static GrandmotherNpc Instance { get; private set; }
        public GrandmaState State { get; private set; } = GrandmaState.Hidden;

        protected override void Awake()
        {
            base.Awake();
            Instance = this;
            corridorPos = transform.position;       // 씬에 놓인 자리 = 복도 엘리베이터 앞
            corridorYaw = transform.eulerAngles.y;
            SetState(GrandmaState.Hidden);
            SetVisible(false);
        }

        private void OnDestroy() { EndCarry(); if (Instance == this) Instance = null; }

        // ═════════════════════ 외부 제어 (Act 3 / Act 4 / 디버그) ═════════════════════
        /// <summary>복도 엘리베이터 앞에서 호출 버튼을 반복해서 누르기 시작한다 (Act 3: 플레이어가 복도에 나왔을 때)</summary>
        public void BeginAtElevator()
        {
            if (begun && State != GrandmaState.AtHome) return;
            begun = true;
            if (State == GrandmaState.AtHome) Warp(corridorPos, corridorYaw);   // 집에 있던 할머니가 현관을 나와 엘리베이터 앞으로 간다
            Show();
            SetState(GrandmaState.PressingElevator);
            panicDeadline = Time.time + T.grandmotherPanicSeconds;
            nextPressAt = Time.time + 1f;
        }

        /// <summary>시나리오 시작: 자기 집(1003호) 거실에 서 있다. 칸막이를 일찍 부수고 들어와도 할머니를 만날 수 있다</summary>
        public void BeginAtHome()
        {
            if (begun) return;
            Transform p = homePoint != null ? homePoint : (GameObject.Find("Spawn_GrandmotherHome") is GameObject g ? g.transform : null);
            if (p == null) return;
            begun = true;
            Show();
            Warp(p.position, p.eulerAngles.y);
            SetState(GrandmaState.AtHome);
        }

        /// <summary>루트 B: 1003호 안에 쓰러져 있는 상태로 시작한다 (연기 속 호흡 곤란)</summary>
        public void BeginFallen(Vector3 position, float yaw)
        {
            if (begun && State != GrandmaState.Hidden && State != GrandmaState.AtHome) return;
            begun = true;
            Show();
            Warp(position, yaw);
            SetState(GrandmaState.Fallen);
            Health01 = 1f;
            if (visualRoot != null) visualRoot.localRotation = Quaternion.Euler(0f, 0f, 88f);   // 누운 자세
            Speak(fallenLine, 4f);
        }

        /// <summary>디버그/Act 가 상태를 강제로 바꾼다 (동행 / 방치 등)</summary>
        public void ForceState(GrandmaState state)
        {
            if (!begun) { begun = true; Show(); }
            if (state == GrandmaState.Fallen && visualRoot != null) visualRoot.localRotation = Quaternion.Euler(0f, 0f, 88f);
            else if (visualRoot != null) visualRoot.localRotation = Quaternion.identity;
            SetState(state);
        }

        public void MarkRescued()
        {
            if (State == GrandmaState.Dead) return;
            SetState(GrandmaState.Rescued);
            ScenarioFlags.Set(EvacKeys.FlagGrandmotherSaved, true);
            MarkNeighborRescued();
        }

        private void Show()
        {
            SetVisible(true);
            if (motor != null) motor.enabled = true;
            Interactable = true;
            IsGone = false;
        }

        private void SetState(GrandmaState s)
        {
            if (s != GrandmaState.FollowingPlayer) EndCarry();   // 동행이 끝나면(구출·사망·대기) 내려놓는다
            State = s;
            stateTime = 0f;
            IsFollowing = s == GrandmaState.FollowingPlayer;
            bool with = s == GrandmaState.FollowingPlayer || s == GrandmaState.Rescued;
            ScenarioFlags.Set(EvacKeys.FlagGrandmotherWith, with);   // 히든 엔딩 조건: 동행 중이거나 구출 완료
            if (s == GrandmaState.Dead) ScenarioFlags.Set(EvacKeys.FlagGrandmotherDead, true);
        }

        // ═════════════════════ 업데이트 ═════════════════════
        private void Update()
        {
            if (GameFlow.GameplayBlocked) return;
            float dt = Time.deltaTime;
            stateTime += dt;

            switch (State)
            {
                case GrandmaState.AtHome:
                    if (Vector3.Distance(PlayerPos, transform.position) < 5f) FaceToward(PlayerPos);
                    ApplyMove(Vector3.zero);
                    break;

                case GrandmaState.PressingElevator:
                    UpdatePressing();
                    if (UpdateBreathing(dt)) Collapse();
                    break;

                case GrandmaState.Persuaded:
                    FaceToward(PlayerPos);
                    ApplyMove(Vector3.zero);
                    if (UpdateBreathing(dt)) Collapse();
                    break;

                case GrandmaState.FollowingPlayer:
                    if (!carried) UpdateFollow(T.grandmotherFollowSpeed, waitLine);   // 업혀 있으면 LateUpdate 가 등 위치를 따라붙인다
                    else if (Keyboard.current != null && Keyboard.current.gKey.wasPressedThisFrame && !GameFlow.IsModalOpen) PutDown();   // G: 어디서든 내려놓기
                    if (UpdateBreathing(dt)) Collapse();
                    break;

                case GrandmaState.WalkingToWindow:
                    UpdateWalkToWindow(dt);
                    break;

                case GrandmaState.ReturningHome:
                    UpdateReturnHome();
                    break;

                case GrandmaState.Panic:
                    UpdatePanic();
                    break;

                case GrandmaState.Fallen:
                    ApplyMove(Vector3.zero);
                    // 구출되지 않으면 일정 시간 뒤 의식을 잃는다 (연기 + 시간)
                    Health01 = Mathf.Max(0f, 1f - stateTime / Mathf.Max(1f, T.grandmotherFallenSeconds));
                    if (Health01 <= 0f) Collapse();
                    break;
            }
        }

        // ═════════════════════ 가스 경고 → 창문 열기 ═════════════════════
        private ToggleInteractable FindWindow() => InteractableObject.FindById(windowId) as ToggleInteractable;

        private ToggleInteractable FindBalconyDoor() => InteractableObject.FindById(balconyDoorId) as ToggleInteractable;

        private Vector3 HomePosition()
        {
            Transform home = homePoint != null ? homePoint : (GameObject.Find("Spawn_GrandmotherHome") is GameObject g ? g.transform : null);
            return home != null ? home.position : transform.position;
        }

        // 길: 거실 → (닫혀 있으면 베란다 미닫이문을 열고) → 문을 지나 베란다 → 바깥 유리창 앞. 돌아올 때는 거꾸로.
        // 문은 거실(-z)에서 베란다(+z)로 열리는 북쪽 벽에 있다. 문/창이 없는 구버전 씬이면 있는 것만 쓴다.
        private readonly List<Vector3> walkPts = new List<Vector3>();
        private int walkIdx;
        private int doorPtIdx = -1;        // 이 지점에 도착하면 베란다 문을 연다
        private float stuckT, bestDist;

        private void BuildWalkRoute(bool toWindow)
        {
            walkPts.Clear(); doorPtIdx = -1; walkIdx = 0; stuckT = 0f; bestDist = float.MaxValue;
            float y = transform.position.y;
            ToggleInteractable door = FindBalconyDoor();
            ToggleInteractable w = FindWindow();
            Vector3 doorFront = door != null ? new Vector3(door.transform.position.x, y, door.transform.position.z - 0.9f) : Vector3.zero;
            Vector3 doorPass = door != null ? new Vector3(door.transform.position.x, y, door.transform.position.z + 0.7f) : Vector3.zero;
            if (toWindow)
            {
                if (door != null) { walkPts.Add(doorFront); doorPtIdx = 0; walkPts.Add(doorPass); }
                if (w != null) walkPts.Add(new Vector3(w.transform.position.x + 0.5f, y, w.transform.position.z - 0.9f));   // 바깥 유리창 앞(적재물 앞쪽)
            }
            else
            {
                if (door != null) { walkPts.Add(doorPass); walkPts.Add(doorFront); }
                walkPts.Add(HomePosition());
            }
        }

        /// <summary>현재 길을 따라 걷는다. 끝에 도착하면 true. 한 지점에서 오래 막히면 그 지점으로 옮겨 길이 끊기지 않게 한다</summary>
        private bool FollowWalkRoute(float dt)
        {
            if (walkIdx >= walkPts.Count) return true;
            Vector3 target = walkPts[walkIdx];
            Vector3 d = target - transform.position; d.y = 0f;
            float dist = d.magnitude;
            if (dist < bestDist - 0.02f) { bestDist = dist; stuckT = 0f; } else stuckT += dt;
            bool arrived = MoveToward(target, windowWalkSpeed, 0.25f);
            if (!arrived && stuckT > 3f) { Warp(new Vector3(target.x, transform.position.y, target.z), transform.eulerAngles.y); arrived = true; }
            if (!arrived) return false;
            if (walkIdx == doorPtIdx)
            {
                ToggleInteractable door = FindBalconyDoor();
                windowT += dt;
                if (door != null) FaceToward(door.transform.position);
                if (windowT < 0.8f) return false;   // 문 손잡이를 잡는 동안 잠깐 선다
                if (door != null && !door.IsOn) door.SetState(true);   // 베란다 문을 연다
                windowT = 0f;
            }
            walkIdx++; bestDist = float.MaxValue; stuckT = 0f;
            return walkIdx >= walkPts.Count;
        }

        private void UpdateWalkToWindow(float dt)
        {
            ToggleInteractable w = FindWindow();
            if (w == null) { SetState(GrandmaState.AtHome); return; }   // 창문이 없는 씬이면 경고만 받은 채 그대로
            if (walkPts.Count == 0) BuildWalkRoute(true);
            if (!FollowWalkRoute(dt)) return;
            FaceToward(w.transform.position);
            windowT += dt;
            if (windowT < windowOpenSeconds) return;
            if (!w.IsOn) w.SetState(true);   // 바깥 유리창을 연다
            windowOpenedByGrandma = true;
            ScenarioFlags.Set("grandmother_opened_window", true);
            Speak(windowOpenedLine, 4.5f);
            if (ScoreSystem.Instance != null) ScoreSystem.Instance.Increment("neighbor_grandmother_window");
            walkPts.Clear();
            SetState(GrandmaState.ReturningHome);
        }

        private void UpdateReturnHome()
        {
            if (walkPts.Count == 0) BuildWalkRoute(false);
            if (FollowWalkRoute(Time.deltaTime)) { walkPts.Clear(); SetState(GrandmaState.AtHome); }
        }

        private void UpdatePressing()
        {
            if (elevatorStandPoint != null) FaceToward(elevatorStandPoint.position);
            ApplyMove(Vector3.zero);
            if (arm != null)
            {
                float k = Mathf.Max(0f, Mathf.Sin(Time.time * 6f));
                arm.localPosition = new Vector3(arm.localPosition.x, arm.localPosition.y, 0.18f + 0.12f * k);
            }
            if (Time.time >= nextPressAt)
            {
                nextPressAt = Time.time + Mathf.Max(0.5f, T.grandmotherPressInterval);
                if (buttonAudio != null && buttonAudio.clip != null) buttonAudio.Play();
                if (pressLines != null && pressLines.Length > 0) Speak(pressLines[Random.Range(0, pressLines.Length)], 3.5f);
            }
            // 방치: 일정 시간 안에 말을 걸지 않으면 엘리베이터에 타려고 한다
            if (Time.time >= panicDeadline)
            {
                SetState(GrandmaState.Panic);
                panicDeadline = Time.time + T.grandmotherBoardSeconds;
                Speak(panicLine, 3.5f);
                EventBus.ShowScent("할머니가 엘리베이터 쪽으로 걸어간다!");
            }
        }

        private void UpdatePanic()
        {
            Vector3 target = elevatorStandPoint != null ? elevatorStandPoint.position : transform.position;
            MoveToward(target, 1.2f, 0.4f);
            if (Time.time < panicDeadline) return;

            // 엘리베이터 탑승 → 화재 중 엘리베이터는 승강로 연기로 멈춘다 (비그래픽: 문이 닫히고 화면 밖)
            EventBus.ShowMessage(boardedMessage);
            if (ScoreSystem.Instance != null) { ScoreSystem.Instance.Increment("neighbor_grandmother_elevator"); ScoreSystem.Instance.Increment("risk_attempts_total"); }
            Debug.Log("[Risk] grandmother boarded the elevator during fire");
            SetState(GrandmaState.Dead);
            Vanish();
        }

        public override void ElevatorVictim()
        {
            if (State == GrandmaState.Dead || State == GrandmaState.Rescued) return;
            SetState(GrandmaState.Dead);
            base.ElevatorVictim();
        }

        private void Collapse()
        {
            if (State == GrandmaState.Dead) return;
            EventBus.ShowMessage(collapsedMessage);
            if (ScoreSystem.Instance != null) ScoreSystem.Instance.Increment("neighbor_grandmother_collapsed");
            SetState(GrandmaState.Dead);
            if (visualRoot != null) visualRoot.localRotation = Quaternion.Euler(0f, 0f, 88f);
            Interactable = false;
            IsFollowing = false;
        }

        // ═════════════════════ 대화 ═════════════════════
        public override float HoldSeconds => State == GrandmaState.Fallen ? T.npcLiftHoldSeconds : 0f;

        public override string GetPrompt()
        {
            switch (State)
            {
                case GrandmaState.Fallen: return "할머니 부축해서 일으키기";
                case GrandmaState.WalkingToWindow: return "창문 밖으로 밀어버린다";
                case GrandmaState.FollowingPlayer when carried: return "할머니 내려드리기";
                case GrandmaState.FollowingPlayer: return "할머니와 이야기하기";
                default: return "할머니에게 말 걸기";
            }
        }

        public override bool CanInteract(PlayerInteractor interactor)
        {
            if (!base.CanInteract(interactor)) return false;
            return State != GrandmaState.Hidden && State != GrandmaState.Dead && State != GrandmaState.Rescued;
        }

        protected override void OnInteract(PlayerInteractor interactor)
        {
            if (State == GrandmaState.Fallen)
            {
                if (visualRoot != null) visualRoot.localRotation = Quaternion.identity;
                SetState(GrandmaState.FollowingPlayer);
                ScenarioFlags.Set(EvacKeys.FlagGrandmotherSaved, true);
                MarkNeighborRescued();
                Speak(liftedLine, 4f);
                if (ScoreSystem.Instance != null) ScoreSystem.Instance.Increment("neighbor_grandmother_lifted");
                Publish(ScenarioEventType.Interacted);
                return;
            }
            if (State == GrandmaState.WalkingToWindow) { AskPush(); return; }
            if (State == GrandmaState.FollowingPlayer && carried) { PutDown(); return; }
            base.OnInteract(interactor);
        }

        protected override void OpenDialogue(ChoicePanel panel)
        {
            var options = new List<ChoicePanel.Option>();
            string body;

            switch (State)
            {
                case GrandmaState.AtHome:
                    if (!ScenarioFlags.GetBool(ElevatorHazardSystem.FireModeFlag))
                    {
                        if (warnedAboutGas)
                            body = windowOpenedByGrandma ? "할머니가 열어 둔 창문으로 바람이 들어온다. \"덕분에 한결 낫네요.\"" : "할머니가 고개를 끄덕인다. \"알려줘서 고마워요.\"";
                        else
                        {
                            body = "할머니가 코를 막고 두리번거린다. \"어디서 가스 냄새가 나는 것 같은데…\"";
                            options.Add(new ChoicePanel.Option("가스 냄새가 나요. 불이나 스위치는 켜지 말고 창문을 열어 두세요", WarnAboutGas));
                        }
                    }
                    else
                    {
                        body = "할머니가 겁에 질려 있다. \"방금 쾅 소리가 났어요! 무슨 일이야, 이게…\"";
                        options.Add(new ChoicePanel.Option("저와 함께 나가요 (동행)", StartFollowing));
                        options.Add(new ChoicePanel.Option("제 등에 업히세요 (업고 가기)", StartCarrying));
                        if (PlayerHasWetTowel) options.Add(new ChoicePanel.Option("젖은 수건을 건네고 함께 가기", () => { if (TryGiveWetTowel()) Speak(towelThanksLine, 3.5f); StartFollowing(); }));
                    }
                    break;

                case GrandmaState.PressingElevator:
                case GrandmaState.Panic:
                    body = "할머니가 엘리베이터 버튼을 계속 누르고 있다. 기침이 심하다.";
                    options.Add(new ChoicePanel.Option("엘리베이터는 위험해요. 계단으로 가요", Persuade));
                    if (PlayerHasWetTowel) options.Add(new ChoicePanel.Option("젖은 수건으로 입과 코를 막으세요 (수건 건네기)", GiveTowelAndPersuade));
                    options.Add(new ChoicePanel.Option("제 등에 업히세요. 계단으로 업고 갈게요 (업고 가기)", StartCarrying));
                    options.Add(new ChoicePanel.Option("같이 엘리베이터 버튼을 눌러 본다", PressElevatorTogether));
                    break;

                case GrandmaState.Persuaded:
                    body = "할머니가 불안한 얼굴로 당신을 본다.";
                    options.Add(new ChoicePanel.Option("저와 함께 가요 (동행)", StartFollowing));
                    options.Add(new ChoicePanel.Option("제 등에 업히세요 (업고 가기)", StartCarrying));
                    if (!HasTowel && PlayerHasWetTowel) options.Add(new ChoicePanel.Option("젖은 수건 건네기", () => { if (TryGiveWetTowel()) Speak(towelThanksLine, 3.5f); }));
                    break;

                default: // FollowingPlayer
                    body = "할머니가 당신을 따라오고 있다.";
                    options.Add(new ChoicePanel.Option("여기서 잠시 기다려 주세요", () => { SetState(GrandmaState.Persuaded); }));
                    if (!HasTowel && PlayerHasWetTowel) options.Add(new ChoicePanel.Option("젖은 수건 건네기", () => { if (TryGiveWetTowel()) Speak(towelThanksLine, 3.5f); }));
                    options.Add(new ChoicePanel.Option("제 등에 업히세요 (업고 가기)", StartCarrying));
                    break;
            }
            panel.Show("1003호 할머니", body, options);
        }

        private void WarnAboutGas()
        {
            if (warnedAboutGas) return;
            warnedAboutGas = true;
            Speak("그래요? 그럼 창문부터 열어야겠네. 알려줘서 고마워요.", 4f);
            if (ScoreSystem.Instance != null) ScoreSystem.Instance.Increment("neighbor_grandmother_warned");
            windowT = 0f; walkPts.Clear();
            SetState(GrandmaState.WalkingToWindow);   // 베란다 문을 열고 바깥 창문을 열러 걸어간다
        }

        // ═════════════════════ 밀어버린다 (예/아니오 확인) ═════════════════════
        private void AskPush()
        {
            if (ChoicePanel.Instance == null) return;
            var options = new List<ChoicePanel.Option>
            {
                new ChoicePanel.Option("예 — 밀어버린다", PushOutWindow),
                new ChoicePanel.Option("아니오", null),
            };
            ChoicePanel.Instance.Show("창문 밖으로 밀어버린다", "정말 밀까요?", options, false);
        }

        private void PushOutWindow()
        {
            if (State != GrandmaState.WalkingToWindow) return;   // 확인하는 사이 상태가 바뀌었으면 취소
            ToggleInteractable w = FindWindow();
            if (w != null && !w.IsOn) w.SetState(true);
            WasPushed = true;
            ScenarioFlags.Set("grandmother_pushed", true);
            if (ScoreSystem.Instance != null) ScoreSystem.Instance.Increment("neighbor_grandmother_pushed");
            Speak("앗…!", 1.5f);
            EventBus.ShowMessage(pushedMessage);   // 비그래픽: 장면은 보여주지 않고 문구와 화면 밖 처리만
            SetState(GrandmaState.Dead);
            Vanish();
            Debug.Log("[Risk] player pushed the grandmother out of the window");
        }

        // ═════════════════════ 업고 가기 ═════════════════════
        private void StartCarrying()
        {
            SetState(GrandmaState.FollowingPlayer);
            ScenarioFlags.Set(EvacKeys.FlagGrandmotherSaved, true);
            MarkNeighborRescued();
            if (!TryBeginCarry()) { EventBus.ShowMessage("할머니가 당신을 따라온다. 걸음이 느리니 보폭을 맞추자."); return; }
            Speak(carryLine, 4f);
            EventBus.ShowMessage($"할머니를 등에 업었다. 걸음이 느려진다. [{PutDownKeyLabel}] 키로 내려놓을 수 있다.");
            if (ScoreSystem.Instance != null) ScoreSystem.Instance.Increment("neighbor_grandmother_carried");
        }

        private bool TryBeginCarry()
        {
            if (Player == null) return false;
            carried = true;
            playerBody = Player.GetComponent<CharacterController>();
            if (playerBody != null && motor != null) Physics.IgnoreCollision(motor, playerBody, true);   // 등에 붙은 몸이 플레이어를 밀지 않게
            Player.CarrySpeedMultiplier = carrySpeedMultiplier;
            ShowCarryHint();
            PlaceOnBack();
            return true;
        }

        private void EndCarry()
        {
            if (!carried) return;
            carried = false;
            if (playerBody != null && motor != null) Physics.IgnoreCollision(motor, playerBody, false);
            if (Player != null) Player.CarrySpeedMultiplier = 1f;
            if (visualRoot != null && visualRoot != transform) visualRoot.localRotation = Quaternion.identity;
            HideCarryHint();
        }

        /// <summary>업고 있는 동안 화면 왼쪽 위에 내리는 키를 계속 보여 준다 (HUD 프리팹을 건드리지 않는 런타임 오버레이)</summary>
        private void ShowCarryHint()
        {
            HideCarryHint();
            carryHint = new GameObject("CarryHint", typeof(RectTransform));
            var canvas = carryHint.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 80;
            var scaler = carryHint.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var bg = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(carryHint.transform, false);
            var brt = (RectTransform)bg.transform;
            brt.anchorMin = brt.anchorMax = new Vector2(0f, 1f); brt.pivot = new Vector2(0f, 1f);
            brt.anchoredPosition = new Vector2(40f, -40f); brt.sizeDelta = new Vector2(560f, 64f);
            bg.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);
            bg.GetComponent<Image>().raycastTarget = false;

            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(bg.transform, false);
            var lrt = (RectTransform)label.transform;
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = new Vector2(18f, 4f); lrt.offsetMax = new Vector2(-18f, -4f);
            var t = label.GetComponent<TextMeshProUGUI>();
            HUD hud = FindFirstObjectByType<HUD>(FindObjectsInactive.Include);
            TMP_Text any = hud != null ? hud.GetComponentInChildren<TMP_Text>(true) : null;
            if (any != null) t.font = any.font;
            t.text = $"할머니를 업고 있다    <b>[{PutDownKeyLabel}]</b> 내려놓기";
            t.fontSize = 30f; t.color = new Color(1f, 0.93f, 0.6f); t.alignment = TextAlignmentOptions.MidlineLeft; t.raycastTarget = false;
        }

        private void HideCarryHint()
        {
            if (carryHint != null) Destroy(carryHint);
            carryHint = null;
        }

        private void PutDown()
        {
            if (!carried) return;
            Vector3 at = PlayerPos + (Player != null ? Player.transform.forward : transform.forward) * 0.9f;
            float yaw = Player != null ? Player.transform.eulerAngles.y + 180f : 0f;
            EndCarry();
            Warp(at, yaw);
            SetState(GrandmaState.Persuaded);   // 그 자리에서 다시 동행을 기다린다
            Speak(waitLine, 3f);
        }

        private void PlaceOnBack()
        {
            if (Player == null || motor == null) return;
            Transform pt = Player.transform;
            Vector3 pos = pt.position - pt.forward * 0.32f + Vector3.up * 0.3f;
            bool was = motor.enabled;
            motor.enabled = false;   // 컨트롤러가 켜져 있으면 transform 이동이 덮어써진다
            transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, pt.eulerAngles.y, 0f));
            motor.enabled = was;
            if (visualRoot != null && visualRoot != transform) visualRoot.localRotation = Quaternion.Euler(-22f, 0f, 0f);   // 등에 기댄 자세
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (carried && State == GrandmaState.FollowingPlayer && !IsGone) PlaceOnBack();
        }

        private void Persuade()
        {
            SetState(GrandmaState.Persuaded);
            Speak(persuadedLine, T.npcPersuadeSeconds + 1.5f);
            if (ScoreSystem.Instance != null) ScoreSystem.Instance.Increment("neighbor_grandmother_persuaded");
        }

        private void GiveTowelAndPersuade()
        {
            if (TryGiveWetTowel()) Speak(towelThanksLine, T.npcPersuadeSeconds + 1.5f);
            Persuade();
        }

        private void StartFollowing()
        {
            SetState(GrandmaState.FollowingPlayer);
            ScenarioFlags.Set(EvacKeys.FlagGrandmotherSaved, true);
            MarkNeighborRescued();
            EventBus.ShowMessage("할머니가 당신을 따라온다. 걸음이 느리니 보폭을 맞추자.");
        }

        private void PressElevatorTogether()
        {
            // 위험한 선택도 막지 않는다 — ElevatorHazardSystem 이 화재 중 결과(화상·무반응·화염·질식)를 굴린다
            if (ElevatorController.Instance != null) ElevatorController.Instance.Call(transform);
        }
    }
}

