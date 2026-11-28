#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using GameCore;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameGameplay
{
    /// <summary>
    /// 런타임 스모크 테스트 (에디터 플레이 모드 / 개발 빌드 전용). 메뉴: Tools > GameUI > Debug > Run Runtime Smoke Test
    /// GameScene 을 여러 번 새로 불러 (재시작 5회) 타이머·이벤트 구독 수가 누적되지 않는지 확인하고,
    /// Act 3~4 의 NPC / 루트 A·B·C·D / 엔딩(히든 포함) / 타임아웃 사망을 DebugPanel 점프 + 상호작용 호출로 따라가 PASS/FAIL 을 남긴다.
    /// 실행 중 발생한 에러/예외 로그 수도 집계한다. 결과는 Console 과 프로젝트 루트의 smoke_results.txt 에 기록된다.
    /// 게임 시간은 timeScale 로 빠르게 돌린다 (실시간 대기를 줄이기 위해).
    /// </summary>
    public class ScenarioSmokeTest : MonoBehaviour
    {
        private const string SessionKey = "ScenarioSmokeTest.Run";
        private const float Speed = 5f;

        private readonly List<string> lines = new List<string>();
        private int pass, fail, errorLogs;
        private readonly List<string> errorSamples = new List<string>();
        private string sceneName;

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStart()
        {
            if (!UnityEditor.SessionState.GetBool(SessionKey, false)) return;
            UnityEditor.SessionState.SetBool(SessionKey, false);
            Begin();
        }
#endif

        public static void Begin()
        {
            var go = new GameObject("ScenarioSmokeTest");
            DontDestroyOnLoad(go);
            go.AddComponent<ScenarioSmokeTest>();
        }

        private void OnEnable() => Application.logMessageReceived += OnLog;
        private void OnDisable() => Application.logMessageReceived -= OnLog;

        private void OnLog(string msg, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (stack != null && stack.Contains("UnityEditor.Search")) return;   // 에디터 자체의 검색 인덱싱 예외는 게임 코드와 무관
            errorLogs++;
            if (errorSamples.Count < 12) errorSamples.Add($"{type}: {msg}");
        }

        private void Start() { sceneName = SceneManager.GetActiveScene().name; StartCoroutine(RunAll()); }

        // ═════════════════════ 보고 ═════════════════════
        private void Check(string name, bool ok, string detail = "")
        {
            if (ok) pass++; else fail++;
            string line = $"[Smoke] {(ok ? "PASS" : "FAIL")}  {name}  {detail}";
            lines.Add(line);
            if (ok) Debug.Log(line); else Debug.LogWarning(line);
        }

        private void Info(string s) { lines.Add("[Smoke] " + s); Debug.Log("[Smoke] " + s); }

        private void Clk(string tag)
        {
            GameClock c = GameClock.Instance;
            Info($"  ({tag}) timeScale={Time.timeScale:0.0} time={Time.time:0.0} gameSec={(c != null ? c.GameSeconds : -1f):0.0} grandma={(GrandmotherNpc.Instance != null ? GrandmotherNpc.Instance.State.ToString() : "-")} young={(YoungManNpc.Instance != null ? YoungManNpc.Instance.State.ToString() : "-")} act={ScenarioStateMachine.Instance.CurrentIndex + 1}");
        }

        // ═════════════════════ 공통 헬퍼 ═════════════════════
        private IEnumerator LoadFresh()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(sceneName);
            yield return null;
            yield return null;
            float t = 0f;
            while ((ScenarioRunner.Instance == null || !ScenarioRunner.Instance.IsReady || GameClock.Instance == null || DeathAndEnding.Instance == null) && t < 20f) { t += Time.unscaledDeltaTime; yield return null; }
            yield return Wait(0.6f);
            Time.timeScale = Speed;
        }

        private IEnumerator Wait(float realSeconds)
        {
            for (float t = 0f; t < realSeconds; t += Time.unscaledDeltaTime) yield return null;
        }

        private IEnumerator WaitUntil(Func<bool> cond, float realTimeout, Action<bool> result = null)
        {
            float t = 0f;
            while (!cond() && t < realTimeout) { t += Time.unscaledDeltaTime; yield return null; }
            result?.Invoke(cond());
        }

        /// <summary>환경 변수 SMOKE_ONLY="ladder,gas" 처럼 주면 이름에 그 단어가 들어간 테스트만 돌린다 (비우면 전부)</summary>
        private static bool Selected(string name)
        {
            string only = Environment.GetEnvironmentVariable("SMOKE_ONLY");
            if (string.IsNullOrEmpty(only)) return true;
            foreach (string w in only.Split(','))
                if (w.Trim().Length > 0 && name.IndexOf(w.Trim(), StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private IEnumerator Safe(string name, IEnumerator inner)
        {
            if (!Selected(name)) yield break;
            while (true)
            {
                object cur;
                try { if (!inner.MoveNext()) break; cur = inner.Current; }
                catch (Exception e) { Check(name + " (exception)", false, e.GetType().Name + ": " + e.Message); yield break; }
                yield return cur;
            }
        }

        private static PlayerController Player => FindFirstObjectByType<PlayerController>();
        private static DeathAndEnding DE => DeathAndEnding.Instance;

        private static void TeleportTo(Vector3 pos, float yaw = 0f)
        {
            PlayerController p = Player;
            p.Teleport(pos, yaw);
            if (HazardManager.Instance != null) HazardManager.Instance.ResyncPlayerZones(pos + Vector3.up);
        }

        private static T By<T>(string id) where T : InteractableObject => EvacDirector.FindById<T>(id);
        private static void Use(string id) { InteractableObject o = By<InteractableObject>(id); if (o != null) o.TryInteract(null); else Debug.LogWarning("[Smoke] missing interactable " + id); }

        private static void Jump(int act, bool hot, bool blocked, bool early)
            => S03Bootstrap.DebugExt.JumpToAct(act, hot, blocked, early);

        private static void Give(string id) => DebugPanel.GiveItem(id);

        // ═════════════════════ 실행 ═════════════════════
        private IEnumerator RunAll()
        {
            Info($"smoke test start (scene={sceneName}, speed x{Speed})");
            yield return Safe("restart x5", RestartCycles());
            yield return Safe("hidden npcs do not block the corridor", HiddenNpcsNoCollision());
            yield return Safe("act3 corridor / npc neglect", Act3Neglect());
            yield return Safe("act3 persuade / stairs / handoff", Act3Persuade());
            yield return Safe("grandmother gas warning → window", GrandmaWindowOpen());
            yield return Safe("grandmother push confirm (no / yes)", GrandmaPush());
            yield return Safe("grandmother piggyback carry", GrandmaCarry());
            yield return Safe("fall hazards vs stairwell", FallHazardsVsStairs());
            yield return Safe("stairwell jump simulation (no fall death)", StairJumpSim());
            yield return Safe("stair fire doors (aim + toggle)", StairFireDoors());
            yield return Safe("jump at closed windows/balcony glass (no fall while glass intact)", JumpAtWindows());
            yield return Safe("player sequence: vent + seal shelter + 119 during act 1 (must keep progressing)", EarlyShelterSequence());
            yield return Safe("shelter survival: kit, auto rescue", ShelterSurvival("towels x2 + tape x1 (no E press: auto rescue)", towels: 2, tapes: 1, pressExit: false));
            yield return Safe("shelter survival: tape + towels", ShelterSurvival("tape x1 + towels x3", towels: 3, tapes: 1, pressExit: true));
            yield return Safe("shelter survival: player's kit (2 towels + 1 tape)", ShelterSurvival("towels x2 + tape x1", towels: 2, tapes: 1, pressExit: true));
            yield return Safe("shelter rescue ladder placement", LadderPlacement());
            yield return Safe("shelter toxic gas (door / seal)", ShelterGas());
            yield return Safe("route C shelter", RouteC());
            yield return Safe("route A rooftop", RouteA());
            yield return Safe("route B partition + hidden ending", RouteB());
            yield return Safe("route D descent", RouteD());
            yield return Safe("act4 timeout death", Act4Timeout());
            yield return Safe("elevator selector random", ElevatorRandom());
            yield return Safe("elevator normal (before fire)", ElevatorNormal());
            yield return Safe("elevator scenario A (stall + smoke)", ElevatorA(pressFloor: true));
            yield return Safe("elevator scenario A (idle timeout)", ElevatorA(pressFloor: false));
            yield return Safe("elevator scenario B near (death)", ElevatorB(near: true));
            yield return Safe("elevator scenario B far (survive + fire)", ElevatorB(near: false));
            yield return Safe("restart again after endings", RestartCycles(2, "after-ending"));

            Check("no error/exception logs during run", errorLogs == 0, $"errors={errorLogs}  {string.Join(" | ", errorSamples)}");
            Info($"smoke test done: PASS {pass} / FAIL {fail}");
            WriteResults();
            Time.timeScale = 1f;
#if UNITY_EDITOR
            if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(fail == 0 ? 0 : 3);
            else UnityEditor.EditorApplication.isPlaying = false;
#endif
            Destroy(gameObject);
        }

        private void WriteResults()
        {
            try
            {
                string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "smoke_results.txt"));
                var sb = new StringBuilder();
                foreach (string l in lines) sb.AppendLine(l);
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception e) { Debug.LogWarning("[Smoke] could not write results: " + e.Message); }
        }

        // ───────── 재시작 반복: 타이머/구독이 누적되지 않아야 한다 ─────────
        private IEnumerator RestartCycles(int count = 5, string tag = "restart")
        {
            var subs = new List<int>(); var timers = new List<int>(); var runIds = new List<int>();
            for (int i = 0; i < count; i++)
            {
                yield return LoadFresh();
                yield return Wait(1.2f);
                subs.Add(EventBus.SubscriptionCount());
                timers.Add(GameClock.Instance != null ? GameClock.Instance.ActiveTimerCount : -1);
                runIds.Add(GameRunContext.RunId);
            }
            Info($"{tag}: runIds=[{string.Join(",", runIds)}] subs=[{string.Join(",", subs)}] timers=[{string.Join(",", timers)}]");
            Check($"{tag}: RunId increments each load", runIds[count - 1] - runIds[0] == count - 1);
            bool subsStable = true, timersStable = true;
            for (int i = 1; i < count; i++) { if (subs[i] != subs[0]) subsStable = false; if (timers[i] != timers[0]) timersStable = false; }
            Check($"{tag}: EventBus subscription count stable", subsStable, $"[{string.Join(",", subs)}]");
            Check($"{tag}: active timer count stable", timersStable, $"[{string.Join(",", timers)}]");
        }

        // ───────── Act 3: 방치 (청년은 계단으로, 할머니는 엘리베이터로) ─────────
        private IEnumerator Act3Neglect()
        {
            yield return LoadFresh();
            DebugFlags.Invulnerable = true;   // 5배속에서 복도 연기로 먼저 죽지 않게 (이 시나리오는 NPC·계단 판정만 본다)
            Jump(3, hot: false, blocked: false, early: false);
            yield return Wait(0.3f);
            Check("act3: Act 3 active", ScenarioStateMachine.Instance.CurrentIndex == 2);
            TeleportTo(new Vector3(0f, 0.02f, -1.0f), 270f);
            yield return Wait(0.4f);
            Check("act3: grandmother begins pressing elevator", GrandmotherNpc.Instance != null && GrandmotherNpc.Instance.State == GrandmaState.PressingElevator, GrandmotherNpc.Instance != null ? GrandmotherNpc.Instance.State.ToString() : "null");
            Check("act3: young man waiting", YoungManNpc.Instance != null && YoungManNpc.Instance.State == YoungManState.Waiting);
            Check("act3: corridor flag set", ScenarioFlags.GetBool(EvacKeys.FlagInCorridor));

            Clk("corridor entered");
            bool lost = false;
            yield return WaitUntil(() => ScenarioFlags.GetBool(EvacKeys.FlagYoungManDead), 12f, r => lost = r);
            Clk("after young-man wait");
            Check("act3: neglected young man is lost (non-graphic)", lost);
            Check("act3: neglect opens the stair fire door", By<ToggleInteractable>(EvacKeys.StairFireDoor) != null && By<ToggleInteractable>(EvacKeys.StairFireDoor).IsOn);
            bool gdead = false;
            yield return WaitUntil(() => ScenarioFlags.GetBool(EvacKeys.FlagGrandmotherDead), 14f, r => gdead = r);
            Clk("after grandmother wait");
            Check("act3: neglected grandmother boards elevator (panic → dead)", gdead, GrandmotherNpc.Instance.State.ToString());
            Check("act3: hidden-ending flag off when grandmother lost", !ScenarioFlags.GetBool(EvacKeys.FlagGrandmotherWith));

            // 플레이어가 계단실로 들어가면(방화문은 청년이 열어 둠) 계단 상태를 확인하고 Act 4 로 넘어간다
            TeleportTo(new Vector3(-14.8f, 0.02f, -1.0f), 270f);
            bool act4 = false;
            yield return WaitUntil(() => ScenarioStateMachine.Instance.CurrentIndex == 3, 8f, r => act4 = r);
            Check("act3: stair check completes Act 3 → Act 4", act4);
            Check("act3: stair flags recorded (smoke at open)", ScoreSystem.Instance.HasRecord(EvacKeys.RecStairSmokeAtOpen));
            DebugFlags.Invulnerable = false;
        }

        // ───────── Act 3: 설득 → 동행, 마지막에 계단 확인 ─────────
        private IEnumerator Act3Persuade()
        {
            yield return LoadFresh();
            DebugFlags.Invulnerable = true;
            Jump(3, hot: false, blocked: false, early: false);
            yield return Wait(0.3f);
            Give("wet_towel");
            GrandmotherNpc g = GrandmotherNpc.Instance;
            YoungManNpc y = YoungManNpc.Instance;

            // 청년이 달려가기 전에(약 10초) 먼저 말을 건다: 설득 → 함께 대피
            TeleportTo(new Vector3(-7.4f, 0.02f, -1.0f), 270f);
            yield return Wait(0.3f);
            y.TryInteract(null);
            Check("dialogue(young man): choice panel opens", ChoicePanel.Instance.IsOpen);
            Choose(0);
            yield return Wait(0.2f);
            Check("young man persuaded → follows", y.State == YoungManState.Following, y.State.ToString());
            Check("young man saved flag", ScenarioFlags.GetBool(EvacKeys.FlagYoungManSaved));

            TeleportTo(new Vector3(-0.5f, 0.02f, -1.0f), 180f);
            yield return Wait(0.4f);

            // 대화: 첫 선택지(설득) → Persuaded, 다시 대화 첫 선택지(동행)
            g.TryInteract(null);
            Check("dialogue: choice panel opens", ChoicePanel.Instance != null && ChoicePanel.Instance.IsOpen);
            Choose(0);
            yield return Wait(0.2f);
            Check("grandmother persuaded", g.State == GrandmaState.Persuaded, g.State.ToString());
            g.TryInteract(null);
            Choose(0);
            yield return Wait(0.2f);
            Check("grandmother follows player", g.State == GrandmaState.FollowingPlayer && g.IsFollowing, g.State.ToString());
            Check("hidden-ending flag on while accompanied", ScenarioFlags.GetBool(EvacKeys.FlagGrandmotherWith));

            // 수건 건네기 (젖은 수건 보유)
            g.TryInteract(null);
            Check("towel option offered when player has wet towel", ChoiceCount() >= 3, "options=" + ChoiceCount());
            Choose(1);
            yield return Wait(0.2f);
            Check("towel handed to grandmother", g.HasTowel && !InventorySystem.Instance.Has("wet_towel"));

            // 따라오는지: 플레이어를 6m 이동
            Vector3 before = g.transform.position;
            TeleportTo(new Vector3(-6f, 0.02f, -1.0f), 270f);
            yield return Wait(2.0f);
            float d = Vector3.Distance(new Vector3(g.transform.position.x, 0, g.transform.position.z), new Vector3(Player.transform.position.x, 0, Player.transform.position.z));
            Check("follower AI closes distance to player", d < GameTimingConfig.Current.npcWaitDistance + 3f, $"dist={d:0.0}");

            // 계단실 진입 → Act 4, 동행 유지
            By<ToggleInteractable>(EvacKeys.FrontDoor)?.SetState(false, silent: true);
            TeleportTo(new Vector3(-14.8f, 0.02f, -1.0f), 270f);
            By<ToggleInteractable>(EvacKeys.StairFireDoor)?.SetState(true);
            bool act4 = false;
            yield return WaitUntil(() => ScenarioStateMachine.Instance.CurrentIndex == 3, 8f, r => act4 = r);
            Check("persuade route reaches Act 4", act4);
            Check("grandmother still accompanying into Act 4", g.State == GrandmaState.FollowingPlayer);
            Check("neighbor rescued flag", ScenarioFlags.GetBool(EvacKeys.FlagNeighborRescued));
            DebugFlags.Invulnerable = false;
        }

        // ───────── 할머니: 가스 경고 → 창문 열기 / 밀어버린다(예·아니오) / 업고 가기 ─────────
        private const string WindowId = "u1003_balcony_window";
        private const string BalconyDoorId = "u1003_door_balcony";

        private IEnumerator GrandmaWindowOpen()
        {
            yield return LoadFresh();
            GrandmotherNpc g = GrandmotherNpc.Instance;
            ToggleInteractable w = By<ToggleInteractable>(WindowId);
            Check("grandma: starts at home", g != null && g.State == GrandmaState.AtHome, g != null ? g.State.ToString() : "null");
            Check("grandma: outermost balcony window is openable", w != null && !w.IsOn, w != null ? $"on={w.IsOn}" : "missing");
            if (g == null || w == null) yield break;
            TeleportTo(new Vector3(-3.4f, 0.02f, 5.3f), 270f);
            yield return Wait(0.3f);
            g.TryInteract(null);
            Check("grandma: gas dialogue opens", ChoicePanel.Instance != null && ChoicePanel.Instance.IsOpen);
            Choose(0);
            yield return Wait(0.2f);
            Check("grandma: heads to the window after the gas warning", g.State == GrandmaState.WalkingToWindow, g.State.ToString());
            ToggleInteractable bd = By<ToggleInteractable>(BalconyDoorId);
            bool doorOpened = false;
            yield return WaitUntil(() => bd == null || bd.IsOn, 25f, r => doorOpened = r);
            Check("grandma: opens the balcony sliding door on the way", doorOpened && (bd == null || bd.IsOn), bd != null ? $"on={bd.IsOn} pos={g.transform.position:F1}" : "no door");
            bool opened = false;
            yield return WaitUntil(() => w.IsOn, 25f, r => opened = r);
            Check("grandma: opens the window", opened, $"state={g.State} pos={g.transform.position:F1}");
            Check("grandma: window flag set", ScenarioFlags.GetBool("grandmother_opened_window"));
            bool home = false;
            yield return WaitUntil(() => g.State == GrandmaState.AtHome, 25f, r => home = r);
            Check("grandma: returns home after opening", home, g.State.ToString());
        }

        private IEnumerator GrandmaPush()
        {
            yield return LoadFresh();
            GrandmotherNpc g = GrandmotherNpc.Instance;
            ToggleInteractable w = By<ToggleInteractable>(WindowId);
            if (g == null || w == null) { Check("grandma push: setup", false, "missing npc/window"); yield break; }
            TeleportTo(new Vector3(-3.4f, 0.02f, 5.3f), 270f);
            yield return Wait(0.3f);
            g.TryInteract(null);
            Choose(0);
            yield return Wait(0.6f);
            Check("grandma push: prompt while walking to the window", g.GetPrompt() == "창문 밖으로 밀어버린다", g.GetPrompt());
            // 아니오
            g.TryInteract(null);
            Check("grandma push: confirm panel opens (yes/no)", ChoicePanel.Instance.IsOpen && ChoiceCount() == 2, "options=" + ChoiceCount());
            Choose(1);
            yield return Wait(0.2f);
            Check("grandma push: 'no' keeps her alive and walking", g.State == GrandmaState.WalkingToWindow && !g.WasPushed, g.State.ToString());
            // 예
            g.TryInteract(null);
            Choose(0);
            yield return Wait(0.2f);
            Check("grandma push: 'yes' pushes her out", g.WasPushed && g.State == GrandmaState.Dead && g.IsGone, g.State.ToString());
            Check("grandma push: window open + flag", w.IsOn && ScenarioFlags.GetBool("grandmother_pushed"));
            Check("grandma push: no longer counts as accompanied", !ScenarioFlags.GetBool(EvacKeys.FlagGrandmotherWith));
        }

        private IEnumerator GrandmaCarry()
        {
            yield return LoadFresh();
            DebugFlags.Invulnerable = true;
            Jump(3, hot: false, blocked: false, early: false);
            yield return Wait(0.3f);
            GrandmotherNpc g = GrandmotherNpc.Instance;
            TeleportTo(new Vector3(-0.5f, 0.02f, -1.0f), 180f);
            yield return Wait(0.4f);
            g.TryInteract(null);
            Choose(0);   // 설득
            yield return Wait(0.2f);
            g.TryInteract(null);
            Choose(1);   // 업고 가기 (동행 다음 선택지)
            yield return Wait(0.3f);
            Check("carry: piggyback option works", g.State == GrandmaState.FollowingPlayer && g.IsCarried, g.State + " carried=" + g.IsCarried);
            Check("carry: player slowed", Mathf.Abs(Player.CarrySpeedMultiplier - 0.7f) < 0.05f, $"mult={Player.CarrySpeedMultiplier:0.00}");
            Check("carry: accompanied flag on", ScenarioFlags.GetBool(EvacKeys.FlagGrandmotherWith));
            TeleportTo(new Vector3(-6f, 0.02f, -1.0f), 270f);
            yield return Wait(0.6f);
            float d = Vector3.Distance(g.transform.position, Player.transform.position);
            Check("carry: stays on the player's back", d < 1.0f, $"dist={d:0.00}");
            g.TryInteract(null);   // 뒤돌아 E: 내려놓기
            yield return Wait(0.2f);
            Check("carry: put down returns normal speed", !g.IsCarried && Mathf.Abs(Player.CarrySpeedMultiplier - 1f) < 0.01f && g.State == GrandmaState.Persuaded, g.State + $" mult={Player.CarrySpeedMultiplier:0.00}");
            DebugFlags.Invulnerable = false;
        }

        // ───────── 추락 구역(FallHazard)이 계단·복도 동선과 겹치지 않아야 한다 (계단에서 점프해도 추락 게임 오버가 되면 안 된다) ─────────
        private IEnumerator FallHazardsVsStairs()
        {
            yield return LoadFresh();
            FallHazard[] hz = FindObjectsByType<FallHazard>(FindObjectsInactive.Include);
            // 비상계단 탑(x -20.5~-17, z -4~0.5, y -30~36)과 복도(x -16~0, z -2.5~0.2)
            var stair = new Bounds(new Vector3(-18.7f, 3f, -1.7f), new Vector3(4f, 66f, 4.5f));
            var hall = new Bounds(new Vector3(-8f, 1.2f, -1.2f), new Vector3(16f, 3f, 2.8f));
            int overlaps = 0;
            foreach (FallHazard h in hz)
            {
                foreach (Collider c in h.GetComponents<Collider>())
                {
                    bool st = c.bounds.Intersects(stair), hl = c.bounds.Intersects(hall);
                    Info($"  fall hazard '{h.name}' bounds center={c.bounds.center:F1} size={c.bounds.size:F1} stair={st} hall={hl}");
                    if (st || hl) overlaps++;
                }
            }
            Check("fall hazards: none overlap the stairwell/corridor", overlaps == 0, $"hazards={hz.Length} overlaps={overlaps}");
        }

        // ───────── 계단을 내려가다 점프: 실제 점프 입력(GameInput.JumpPressed → PlayerController)으로 층·구간마다 눌러 본다. 추락 판정이 나면 위치를 기록 ─────────
        private static void PressJump()
        {
            GameInput gi = FindFirstObjectByType<GameInput>(FindObjectsInactive.Include);
            FieldInfo f = typeof(GameInput).GetField("JumpPressed", BindingFlags.Instance | BindingFlags.NonPublic);
            (f?.GetValue(gi) as Action)?.Invoke();
        }

        private static float FallCount => ScoreSystem.Instance != null ? ScoreSystem.Instance.GetRecord("risk_fall_attempts") : 0f;

        private IEnumerator StairJumpSim()
        {
            yield return LoadFresh();
            Jump(4, hot: false, blocked: false, early: true);
            yield return Wait(0.4f);
            PlayerController p = Player;
            p.ControlSuspended = false;
            // 한 층 구간의 지그재그 동선 (계단 탑: 층참 4곳 + 사이 계단) — 각 구간을 4등분한 표본점
            var pts = new System.Collections.Generic.List<Vector2>();
            Vector2[] seq = { new Vector2(-18.8f, -1.6f), new Vector2(-18.8f, -2.4f), new Vector2(-23f, -2.4f), new Vector2(-23f, -1.05f), new Vector2(-18.8f, -1.05f), new Vector2(-18.8f, -2.4f) };
            for (int i = 0; i < seq.Length - 1; i++) for (int k = 0; k < 4; k++) pts.Add(Vector2.Lerp(seq[i], seq[i + 1], k / 4f));
            int tried = 0, falls = 0, died = 0;
            var hits = new System.Collections.Generic.List<string>();
            float baseFalls = FallCount;
            for (int f = 10; f >= 1; f--)
            {
                float yFloor = (f - 10) * 3f;
                foreach (Vector2 q in pts)
                {
                    // 해당 층 높이 근처의 바닥(층참/계단)을 위에서 아래로 찾는다
                    Vector3 from = new Vector3(q.x, yFloor + 2.6f, q.y);
                    if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 5.5f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    TeleportTo(hit.point + Vector3.up * 0.05f, 270f);
                    yield return Wait(0.25f);
                    if (DE.HasEnded) { died++; hits.Add($"사망 직전 {f}F {hit.point:F2} reason={DE.LastDeathReason}"); yield break; }
                    float before = FallCount;
                    PressJump();
                    yield return Wait(0.9f);
                    tried++;
                    if (FallCount > before || DE.HasEnded)
                    {
                        falls++;
                        hits.Add($"{f}F {hit.point:F2} fall={FallCount > before} ended={DE.HasEnded} reason={DE.LastDeathReason}");
                        if (DE.HasEnded) break;
                    }
                }
                if (DE.HasEnded) break;
            }
            foreach (string h in hits) Info("  stair jump hit: " + h);
            Check("stairs: jumping while descending never causes a fall death", falls == 0 && FallCount == baseFalls, $"tried={tried} falls={falls} deaths={(DE.HasEnded ? DE.LastDeathReason.ToString() : "none")}");
        }

        // ───────── 계단 방화문: 복도 끝 방화문 + 계단탑 14·17층 방화문이 조준으로 잡히고(콜라이더가 가리지 않음) 열고 닫힌다 ─────────
        private static bool AimHitsDoor(ToggleInteractable door, out string info)
        {
            info = "no collider";
            Collider[] cols = door.GetComponentsInChildren<Collider>();
            if (cols.Length == 0) return false;
            Bounds b = cols[0].bounds;
            foreach (Collider c in cols) b.Encapsulate(c.bounds);
            foreach (Vector3 side in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
            {
                Vector3 origin = b.center + side * (Mathf.Max(b.extents.x, b.extents.z) + 0.9f);
                Vector3 dir = (b.center - origin).normalized;
                if (!Physics.Raycast(origin, dir, out RaycastHit hit, 3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                InteractableObject io = hit.collider.GetComponentInParent<InteractableObject>();
                if (io == door) { info = $"from {side} hit {hit.collider.name}"; return true; }
                info = $"from {side} blocked by {hit.collider.name}";
            }
            return false;
        }

        private IEnumerator StairFireDoors()
        {
            yield return LoadFresh();
            Jump(4, hot: false, blocked: true, early: false);
            yield return Wait(0.4f);
            foreach ((string id, string label) in new[] { (EvacKeys.StairFireDoor, "corridor stair fire door"), (EvacKeys.FireDoor14, "14F tower fire door"), (EvacKeys.FireDoor17, "17F tower fire door") })
            {
                ToggleInteractable door = By<ToggleInteractable>(id);
                Check($"fire door: {label} exists", door != null);
                if (door == null) continue;
                bool wasOn = door.IsOn;
                string info;
                bool aim = AimHitsDoor(door, out info);
                Check($"fire door: {label} can be aimed at (not hidden behind a collider)", aim, info);
                door.TryInteract(null);
                yield return Wait(0.2f);
                Check($"fire door: {label} toggles with interact", door.IsOn != wasOn, $"{wasOn} -> {door.IsOn}");
                door.TryInteract(null);
                yield return Wait(0.2f);
                Check($"fire door: {label} toggles back", door.IsOn == wasOn, $"now {door.IsOn}");
            }
        }

        // ───────── 처음부터(Act 1) 환기 → 대피공간 문 닫기 → 문틈 밀봉 → 119 신고를 해 둔 채 가만히 있어도 이야기가 계속 진행되는가 ─────────
        private IEnumerator EarlyShelterSequence()
        {
            yield return LoadFresh();
            DebugFlags.Invulnerable = true;   // 폭발·연기 사망으로 끝나지 않고 진행만 본다
            Give("wet_towel"); Give("wet_towel"); Give("duct_tape");
            foreach (string w in new[] { "window_bedroom", "window_living", "window_kitchen" }) { ToggleInteractable t = By<ToggleInteractable>(w); if (t != null && !t.IsOn) t.TryInteract(null); }
            TeleportTo(new Vector3(6.0f, 0.02f, 8.2f), 270f);
            yield return Wait(0.4f);
            ToggleInteractable door = By<ToggleInteractable>(EvacKeys.ShelterFireDoor);
            if (door != null && door.IsOn) door.TryInteract(null);   // 안에서 방화문 닫기
            yield return Wait(0.3f);
            foreach (SealPoint sp in FindObjectsByType<SealPoint>(FindObjectsInactive.Include)) sp.TryInteract(null);
            By<ToggleInteractable>(EvacKeys.ShelterWindow)?.SetState(true);
            Call119Controller.Instance.Report(true);
            yield return Wait(0.4f);
            Info($"  seq start: act={ScenarioStateMachine.Instance.CurrentIndex + 1} sealed={ShelterSealSystem.Instance.SealedSides} doorClosed={ShelterSealSystem.Instance.DoorClosed} called={Call119Controller.Instance.HasCalled}");
            int lastAct = ScenarioStateMachine.Instance.CurrentIndex;
            var timeline = new System.Text.StringBuilder();
            for (int i = 0; i < 40 && !DE.HasEnded; i++)
            {
                yield return Wait(2f);   // 실시간 2초 = 게임 약 10초
                int act = ScenarioStateMachine.Instance.CurrentIndex;
                Act4_Evacuation a4 = FindFirstObjectByType<Act4_Evacuation>(FindObjectsInactive.Include);
                if (act != lastAct) { lastAct = act; timeline.Append($"[t={GameClock.Instance.GameSeconds:0}s -> Act {act + 1}] "); }
                if (i % 4 == 0) Clk($"seq {i}");
                if (DE.HasEnded) break;
                if (act == 3 && a4 != null && a4.CurrentRoute != Act4_Evacuation.Route.None && i % 4 == 0) Info($"    route={a4.CurrentRoute}");
            }
            Info("  seq timeline: " + timeline);
            bool progressed = DE.HasEnded || ScenarioStateMachine.Instance.CurrentIndex >= 3;
            Check("early shelter sequence: story keeps progressing (act 4 or ending)", progressed, $"act={ScenarioStateMachine.Instance.CurrentIndex + 1} ended={DE.HasEnded} ending={DE.LastEndingId} t={GameClock.Instance.GameSeconds:0}s");
            Act4_Evacuation a4f = FindFirstObjectByType<Act4_Evacuation>(FindObjectsInactive.Include);
            if (a4f != null && ScenarioStateMachine.Instance.CurrentIndex >= 3) Check("early shelter sequence: route C adopted", a4f.CurrentRoute == Act4_Evacuation.Route.C, a4f.CurrentRoute.ToString());
            DebugFlags.Invulnerable = false;
        }

        // ───────── 닫힌(멀쩡한) 창·베란다 유리 앞에서 점프해도 추락 사고가 나면 안 된다. 폭발로 유리가 깨진 뒤에만 추락 구역이 켜진다 ─────────
        private IEnumerator JumpAtWindows()
        {
            yield return LoadFresh();
            Renderer glass = null;
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Include)) if (r.gameObject.name == "balcony_glass") { glass = r; break; }
            Check("jump windows: balcony glass renderer exists and is intact", glass != null && glass.enabled, glass != null ? $"enabled={glass.enabled}" : "missing");
            float baseFalls = FallCount;
            var spots = new (string name, Vector3 pos, float yaw)[]
            {
                ("living window", new Vector3(3.2f, 0.02f, 7.0f), 0f),
                ("living window (against)", new Vector3(3.2f, 0.02f, 7.25f), 0f),
                ("bedroom window", new Vector3(1.3f, 0.02f, 7.0f), 0f),
                ("balcony glass (middle)", new Vector3(2.7f, 0.02f, 8.75f), 0f),
                ("balcony glass (left)", new Vector3(0.5f, 0.02f, 8.75f), 0f),
                ("balcony glass (right)", new Vector3(5.0f, 0.02f, 8.75f), 0f),
                ("kitchen window", new Vector3(6.2f, 0.02f, 3.5f), 90f),
            };
            foreach (var sp in spots)
            {
                TeleportTo(sp.pos, sp.yaw);
                yield return Wait(0.3f);
                float before = FallCount;
                PressJump();
                yield return Wait(0.9f);
                Check($"jump windows: no fall jumping at {sp.name} (glass intact)", FallCount == before && !DE.HasEnded, $"fall={FallCount > before} ended={DE.HasEnded} reason={DE.LastDeathReason}");
                if (DE.HasEnded) yield break;
            }
        }

        // ───────── 대피공간 농성: 문 닫기 → 문틈 밀봉 → 창문 → 119 → 구조 대기 중 호흡기가 0 이 되지 않아야 한다 (집 안 연기는 가득, 호흡기는 이미 60%로 시작) ─────────
        // ───────── 대피공간 유독가스: 방화문 열림 → 어지러울 만큼 / 닫았지만 안 막음 → 덜하지만 호흡기 추가 소모 / 4면 밀봉 → 0 ─────────
        private IEnumerator ShelterGas()
        {
            yield return LoadFresh();
            Jump(4, hot: true, blocked: false, early: false);
            yield return Wait(0.4f);
            DebugFlags.Invulnerable = true;
            ScenarioFlags.Set(ElevatorHazardSystem.FireModeFlag, true);
            ShelterSealSystem sys = ShelterSealSystem.Instance;
            ToggleInteractable door = By<ToggleInteractable>(EvacKeys.ShelterFireDoor);
            TeleportTo(new Vector3(6.0f, 0.02f, 8.2f), 270f);
            yield return Wait(0.5f);
            door?.SetState(true);
            yield return WaitUntil(() => !sys.DoorClosed, 5f);
            yield return WaitUntil(() => sys.GasLevel >= sys.TargetGas - 0.02f && sys.TargetGas > 0.5f, 15f);
            float openGas = HazardManager.Instance.PlayerGas;
            Info($"  shelter gas: door open target={sys.TargetGas:0.00} level={sys.GasLevel:0.00} playerGas={openGas:0.00}");
            Check("shelter gas: door open → gas strong enough to make the player dizzy", openGas > 0.45f, $"playerGas={openGas:0.00}");

            door?.SetState(false);
            yield return WaitUntil(() => Mathf.Abs(sys.GasLevel - sys.TargetGas) < 0.02f, 15f);
            float closedGas = sys.GasLevel;
            PlayerVitals vit = FindFirstObjectByType<PlayerVitals>();
            float v0 = vit.Value; float g0 = GameClock.Instance.GameSeconds;
            yield return Wait(1f);
            float unsealedDrain = (v0 - vit.Value) / Mathf.Max(0.01f, GameClock.Instance.GameSeconds - g0);
            Info($"  shelter gas: door closed, unsealed gas={closedGas:0.00} vitals drain={unsealedDrain:0.00}/s");
            Check("shelter gas: closed but unsealed → less gas than open door, still leaking", closedGas > 0.05f && closedGas < openGas, $"closed={closedGas:0.00} open={openGas:0.00}");

            Give("wet_towel"); Give("wet_towel"); Give("duct_tape");
            foreach (SealPoint sp in FindObjectsByType<SealPoint>(FindObjectsInactive.Include)) sp.TryInteract(null);
            yield return WaitUntil(() => sys.GasLevel < 0.01f, 15f);
            Check("shelter gas: four sides sealed → no gas", sys.TargetGas < 0.001f && sys.GasLevel < 0.01f, $"target={sys.TargetGas:0.00} level={sys.GasLevel:0.00}");
            DebugFlags.Invulnerable = false;
        }

        private IEnumerator ShelterSurvival(string label, int towels, int tapes, bool pressExit)
        {
            yield return LoadFresh();
            Jump(4, hot: true, blocked: false, early: false);
            yield return Wait(0.4f);
            PlayerVitals vit = FindFirstObjectByType<PlayerVitals>(FindObjectsInactive.Include);
            for (int i = 0; i < towels; i++) Give("wet_towel");
            for (int i = 0; i < tapes; i++) Give("duct_tape");
            TeleportTo(new Vector3(6.0f, 0.02f, 8.2f), 270f);
            yield return Wait(0.8f);
            vit.Modify(-40f);   // 앞선 막에서 이미 연기를 마셨다고 가정 (60%)
            foreach (SealPoint sp in FindObjectsByType<SealPoint>(FindObjectsInactive.Include)) sp.TryInteract(null);
            By<ToggleInteractable>(EvacKeys.ShelterWindow)?.SetState(true);
            Call119Controller.Instance.Report(true);
            Act4_Evacuation a4 = FindFirstObjectByType<Act4_Evacuation>();
            ShelterSealSystem sys = ShelterSealSystem.Instance;
            float minVit = 1f, maxSmoke = 0f; float t0 = GameClock.Instance.GameSeconds;   // 준비 완료 시각 (문 닫기·4면 밀봉·창문·119 모두 끝난 순간)
            bool ended = false;
            for (int i = 0; i < 400 && !DE.HasEnded; i++)
            {
                HazardManager.Instance.SetSmoke(0.9f);   // 집 안은 연기 가득 (다른 시스템이 낮춰도 매번 되돌린다)
                HazardManager.Instance.FindZone(EvacKeys.ZoneLiving)?.SetSmoke(0.9f);
                yield return Wait(0.2f);
                InteractableObject exitObj = InteractableObject.FindById(LadderExitInteractable.ExitId);
                if (pressExit && exitObj != null) exitObj.TryInteract(null);   // 사다리가 닿으면 창문 앞에서 [E]
                minVit = Mathf.Min(minVit, vit.Normalized);
                maxSmoke = Mathf.Max(maxSmoke, sys.TargetSmoke);
                if (i % 25 == 0) Info($"    [{label}] t+{GameClock.Instance.GameSeconds - t0:0}s vitals={vit.Normalized:0.00} shelterSmoke={sys.TargetSmoke:0.00} seal={sys.SealRatio:0.00} sides={sys.SealedSides} mult={vit.CurrentMultiplier:0.00}");
            }
            ended = DE.HasEnded;
            Info($"  shelter[{label}]: seal={sys.SealRatio:0.00} sides={sys.SealedSides} maxShelterSmoke={maxSmoke:0.00} minVitals={minVit:0.00} ending={DE.LastEndingId} death={DE.LastDeathReason} route={a4.CurrentRoute}");
            Check($"shelter survival [{label}]: rescued without suffocating", ended && DE.LastEndingId == EvacKeys.EndingShelter, $"ending={DE.LastEndingId} death={DE.LastDeathReason} minVitals={minVit:0.00} maxShelterSmoke={maxSmoke:0.00}");
            float rescueTook = GameClock.Instance.GameSeconds - t0;
            float limit = GameTimingConfig.Current.shelterFullPrepRescueSeconds + AerialLadderTruck.RescueSequenceSeconds + (pressExit ? 2f : GameTimingConfig.Current.ladderExitAutoSeconds + 2f);
            Check($"shelter survival [{label}]: full prep (door + 2 towel + 2 tape sides + window + 119) → rescued (incl. firefighter cinematic) within {limit:0} game seconds", ended && rescueTook <= limit, $"took={rescueTook:0.0}s");
        }

        // ───────── 고가사다리차: 지면에 서서 전개하면 바스켓이 대피공간 창문 바로 앞(창턱 아래)에 붙는가 ─────────
        private IEnumerator LadderPlacement()
        {
            yield return LoadFresh();
            Jump(4, hot: true, blocked: false, early: false);
            yield return Wait(0.4f);
            Act4_Evacuation a4 = FindFirstObjectByType<Act4_Evacuation>(FindObjectsInactive.Include);
            var truck = typeof(Act4_Evacuation).GetMethod("SpawnLadderTruck", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(a4, null) as AerialLadderTruck;
            Check("ladder: aerial ladder truck spawns", truck != null);
            if (truck == null) yield break;
            truck.SnapDeployed();
            yield return null;
            ToggleInteractable win = By<ToggleInteractable>(EvacKeys.ShelterWindow);
            Vector3 wp = win != null ? win.transform.position : new Vector3(6.6f, 1.6f, 8.2f);
            Vector3 bp = truck.Basket.position;
            Vector3 front = truck.Basket.TransformPoint(0f, 0f, 0.6f);
            Info($"  truck at {truck.transform.position:F1}  basket floor {bp:F2} front {front:F2}  shelter window {wp:F2}  ground y={EvacTower.GroundY}");
            Check("ladder: truck stands on the ground", Mathf.Abs(truck.transform.position.y - EvacTower.GroundY) < 0.05f, $"y={truck.transform.position.y:F2}");
            Check("ladder: truck parks east of the building", truck.transform.position.x > 10f, $"x={truck.transform.position.x:F1}");
            float faceX = 10f;
            foreach (Collider c in FindObjectsByType<Collider>(FindObjectsSortMode.None)) if (c.name == "SelfBuilding_Lower") faceX = c.bounds.max.x;
            Check("ladder: basket front docks just outside the building face (gap < 0.3m), facing the shelter window", front.x > faceX && front.x - faceX < 0.3f && Mathf.Abs(front.z - 8.2f) < 0.25f, $"front={front:F2} face x={faceX:F2}");
            Check("ladder: basket floor level with the 10F ledge", bp.y > -0.05f && bp.y < 0.15f, $"floor y={bp.y:F2}");
            // 창문 밖 턱: 창문 → 바스켓 출입문까지 걸어갈 바닥이 있고, 가로막는 것이 없어야 한다
            float wz = 8.2f;
            bool floorOk = true; string blocked = null;
            for (float x = 6.9f; x < faceX; x += 0.4f)
                if (!Physics.Raycast(new Vector3(x, 1f, wz), Vector3.down, out RaycastHit fh, 1.3f, ~0, QueryTriggerInteraction.Ignore) || Mathf.Abs(fh.point.y) > 0.1f) floorOk = false;
            foreach (RaycastHit h in Physics.RaycastAll(new Vector3(6.85f, 1.0f, wz), Vector3.right, Mathf.Max(0.1f, front.x - 6.85f), ~0, QueryTriggerInteraction.Ignore))
                if (Solid(h.collider)) { blocked = HierPath(h.collider.transform); break; }
            Check("ladder: ledge floor exists between the window and the basket", floorOk);
            Check("ladder: nothing blocks the walk from the window to the basket", blocked == null, blocked);
            Check("ladder: basket is level", Vector3.Angle(truck.Basket.up, Vector3.up) < 1f);
            Check("ladder: basket faces the building", Vector3.Angle(truck.Basket.forward, Vector3.left) < 3f, $"fwd={truck.Basket.forward:F2}");
            Check("ladder: firefighter rides in the basket", truck.Firefighter != null && truck.Firefighter.transform.IsChildOf(truck.Basket));

            // 전개(0→1)와 하강(0→1) 경로 전체에서 바스켓·붐이 건물 벽 등 단단한 물체를 뚫지 않는가
            string deployHit = SweepLadder(truck, true), lowerHit = SweepLadder(truck, false);
            Check("ladder: deploy path does not pass through walls", deployHit == null, deployHit);
            Check("ladder: descent path does not pass through walls", lowerHit == null, lowerHit);
            truck.SetLowerProgress(1f);
            Info($"  lowered basket floor {truck.Basket.position:F2} (ground {EvacTower.GroundY})");
            Check("ladder: lowered basket ends near the ground", truck.Basket.position.y - EvacTower.GroundY < 2f && truck.Basket.position.y > EvacTower.GroundY, $"y={truck.Basket.position.y:F2}");
            Destroy(truck.gameObject);
        }

        /// <summary>사다리 경로를 0.02 간격으로 적용하며 바스켓 상자 / 붐 선에 걸리는 콜라이더를 찾는다 (트리거·플레이어·숨긴 소품 제외). 없으면 null</summary>
        private string SweepLadder(AerialLadderTruck truck, bool deploy)
        {
            for (int i = 0; i <= 50; i++)
            {
                float t = i / 50f;
                if (deploy) truck.ApplyDeployProgress(t); else truck.SetLowerProgress(t);
                truck.BasketBox(out Vector3 c, out Vector3 half, out Quaternion rot);
                foreach (Collider col in Physics.OverlapBox(c, half * 0.92f, rot, ~0, QueryTriggerInteraction.Ignore))
                    if (Solid(col)) return $"{(deploy ? "deploy" : "descent")} t={t:0.00}: basket hits {HierPath(col.transform)}";
                truck.BoomLine(out Vector3 a, out Vector3 b);
                foreach (RaycastHit h in Physics.RaycastAll(a, (b - a).normalized, (b - a).magnitude, ~0, QueryTriggerInteraction.Ignore))
                    if (Solid(h.collider)) return $"{(deploy ? "deploy" : "descent")} t={t:0.00}: boom hits {HierPath(h.collider.transform)}";
            }
            return null;
        }

        private bool Solid(Collider col)
        {
            if (col == null || col.isTrigger) return false;
            if (Player != null && col.transform.IsChildOf(Player.transform)) return false;
            Renderer r = col.GetComponent<Renderer>();
            return r == null || r.enabled;   // 사다리차 자리에서 숨긴 소품(렌더러 꺼짐)은 보이지 않으니 제외
        }

        private static string HierPath(Transform t)
        {
            string p = t.name;
            for (Transform x = t.parent; x != null && p.Length < 120; x = x.parent) p = x.name + "/" + p;
            return p;
        }

        private static void Choose(int index)
        {
            MethodInfo m = typeof(ChoicePanel).GetMethod("Choose", BindingFlags.Instance | BindingFlags.NonPublic);
            m.Invoke(ChoicePanel.Instance, new object[] { index });
        }

        private static int ChoiceCount()
        {
            FieldInfo f = typeof(ChoicePanel).GetField("current", BindingFlags.Instance | BindingFlags.NonPublic);
            return ((System.Collections.ICollection)f.GetValue(ChoicePanel.Instance)).Count;
        }

        // ───────── 루트 C: 대피공간 ─────────
        private IEnumerator RouteC()
        {
            yield return LoadFresh();
            Jump(4, hot: true, blocked: false, early: false);
            yield return Wait(0.4f);
            Give("wet_towel"); Give("wet_towel"); Give("duct_tape");
            TeleportTo(new Vector3(6.0f, 0.02f, 8.2f), 270f);
            yield return Wait(0.8f);
            Act4_Evacuation a4 = FindFirstObjectByType<Act4_Evacuation>();
            Check("routeC: committed by closing shelter door inside", a4.CurrentRoute == Act4_Evacuation.Route.C, a4.CurrentRoute.ToString());

            foreach (SealPoint s in FindObjectsByType<SealPoint>(FindObjectsInactive.Include)) s.TryInteract(null);
            yield return Wait(0.3f);
            ShelterSealSystem sys = ShelterSealSystem.Instance;
            Check("routeC: four sides sealed", sys.SealedSides == 4, "sides=" + sys.SealedSides);
            Check("routeC: seal ratio > 0.5", sys.SealRatio > 0.5f, $"ratio={sys.SealRatio:0.00}");
            By<ToggleInteractable>(EvacKeys.ShelterWindow).SetState(true);
            Call119Controller.Instance.Report(true);
            Check("routeC: 119 accurate recorded", ScoreSystem.Instance.GetRecord(EvacKeys.RecCall119) >= 2f);
            yield return Wait(0.3f);
            bool ended = false;
            yield return WaitUntil(() => DE.HasEnded, 70f, r => ended = r);
            Check("routeC: ladder arrives → shelter ending", ended && DE.LastEndingId == EvacKeys.EndingShelter, "ending=" + DE.LastEndingId);
            Check("routeC: score finalized with rules", ScoreSystem.Instance.IsFinalized && ScoreSystem.Instance.Breakdown.Count == 14, "lines=" + ScoreSystem.Instance.Breakdown.Count);
            Info($"routeC score {ScoreSystem.Instance.Total}/{ScoreSystem.Instance.MaxTotal} grade {ScoreSystem.Instance.GetGradeLabel()}");
        }

        // ───────── 계단탑 걷기 (루트 A·D) ─────────
        private string walkInfo;

        /// <summary>플레이어 CharacterController 를 직접 움직여 (x, z) 경유점을 걷는다 (중력 포함, 프레임마다 진행 — 동행 NPC 가 따라올 수 있게)</summary>
        private IEnumerator Walk(float speed, params Vector2[] pts)
        {
            walkInfo = null;
            PlayerController p = Player;
            CharacterController cc = p.GetComponent<CharacterController>();
            p.ControlSuspended = true;
            float vy = 0f;
            foreach (Vector2 w in pts)
            {
                float best = float.MaxValue, stuck = 0f;
                while (true)
                {
                    Vector3 d = new Vector3(w.x, 0f, w.y) - new Vector3(cc.transform.position.x, 0f, cc.transform.position.z);
                    float dist = d.magnitude;
                    if (dist < 0.1f) break;
                    if (dist < best - 0.02f) { best = dist; stuck = 0f; }
                    else if ((stuck += Time.deltaTime) > 2.5f) { walkInfo = $"막힘 at {cc.transform.position:F2} → ({w.x:F2}, {w.y:F2})"; p.ControlSuspended = false; yield break; }
                    float move = Mathf.Min(speed * Time.deltaTime, dist);
                    int sub = Mathf.Max(1, Mathf.CeilToInt(move / 0.08f));
                    for (int i = 0; i < sub; i++)
                    {
                        float sdt = Time.deltaTime / sub;
                        vy += -20f * sdt;
                        CollisionFlags f = cc.Move(d / dist * (move / sub) + Vector3.up * vy * sdt);
                        if ((f & CollisionFlags.Below) != 0) vy = -2f;
                    }
                    if (cc.transform.position.y < -40f) { walkInfo = "추락 " + cc.transform.position.ToString("F2"); p.ControlSuspended = false; yield break; }
                    yield return null;
                }
            }
            p.ControlSuspended = false;
        }

        private static readonly Vector2[] UpOneFloor = { new Vector2(-23f, -1.05f), new Vector2(-23f, -2.4f), new Vector2(-18.8f, -2.4f), new Vector2(-18.8f, -1.05f) };
        private static readonly Vector2[] DownOneFloor = { new Vector2(-23f, -2.4f), new Vector2(-23f, -1.05f), new Vector2(-18.8f, -1.05f), new Vector2(-18.8f, -2.4f) };

        // ───────── 등장 전 NPC 는 복도를 막지 않는다 ─────────
        private IEnumerator HiddenNpcsNoCollision()
        {
            yield return LoadFresh();
            GrandmotherNpc gm = GrandmotherNpc.Instance;
            YoungManNpc ym = YoungManNpc.Instance;
            Check("npc: grandmother starts at home inside unit 1003 (not in the corridor)", gm != null && gm.State == GrandmaState.AtHome && gm.transform.position.x < -0.5f && gm.transform.position.z > 0.5f, gm != null ? $"{gm.State} {gm.transform.position:F1}" : "null");
            Check("npc: young man hidden → no body collision", ym != null && ym.State == YoungManState.Hidden && !ym.GetComponent<CharacterController>().enabled, ym != null ? ym.State.ToString() : "null");
            Check("npc: human-shaped visuals (legs/head/arms)", gm != null && gm.transform.Find("Visual/Torso/Head") != null && gm.transform.Find("Visual/Arm") != null && ym != null && ym.transform.Find("Visual/Torso/Head") != null);
            // 엘리베이터 앞(할머니 자리)과 복도 중간(청년 자리)을 지나 계단실 방화문 앞까지 걷는다
            TeleportTo(new Vector3(3.0f, 0.02f, -1.3f), 270f);
            yield return Walk(3f, new Vector2(-0.55f, -1.6f), new Vector2(-8.6f, -1.3f), new Vector2(-13.2f, -1.2f));
            Check("npc: corridor walk not blocked by hidden npcs", walkInfo == null && Player.transform.position.x < -13f, walkInfo ?? Player.transform.position.ToString("F2"));
        }

        // ───────── 루트 A: 옥상 (계단탑을 걸어 올라간다, 할머니 동행) ─────────
        private IEnumerator RouteA()
        {
            yield return LoadFresh();
            Jump(4, hot: false, blocked: true, early: false);
            yield return Wait(0.4f);
            Act4_Evacuation a4 = FindFirstObjectByType<Act4_Evacuation>();
            Check("routeA: options allow A when stairs blocked", a4.Options.a && !a4.Options.b && a4.Options.c);
            TeleportTo(new Vector3(-15.6f, 0.02f, -1.6f), 270f);
            GrandmotherNpc gm = GrandmotherNpc.Instance;
            gm.ForceState(GrandmaState.FollowingPlayer);
            gm.Warp(new Vector3(-14.9f, 0.05f, -1.6f), 270f);
            yield return Walk(3f, new Vector2(-18.8f, -1.6f), new Vector2(-18.8f, -1.05f));
            for (int f = 10; f <= 20 && walkInfo == null; f++)
            {
                yield return Walk(3f, UpOneFloor);
                if (f == 10) Check("routeA: walking up the tower commits A", a4.CurrentRoute == Act4_Evacuation.Route.A, a4.CurrentRoute.ToString());
                if (f + 1 == 14 || f + 1 == 17)
                {
                    string id = f + 1 == 14 ? EvacKeys.FireDoor14 : EvacKeys.FireDoor17;
                    ToggleInteractable door = By<ToggleInteractable>(id);
                    Check($"routeA: {f + 1}F fire door open on the tower landing", door != null && door.IsOn && Vector3.Distance(door.transform.position, new Vector3(-18.24f, (f + 1 - 10) * 3f, -0.18f)) < 0.3f, door != null ? door.transform.position.ToString("F2") : "null");
                    door.SetState(false);
                }
            }
            Check("routeA: walked up to the roof floor (y 33)", walkInfo == null && Mathf.Abs(Player.transform.position.y - 33f) < 0.3f, walkInfo ?? Player.transform.position.ToString("F2"));
            Check("routeA: fire doors managed flag", ScenarioFlags.GetBool(EvacKeys.FlagFireDoorManaged));
            yield return Walk(3f, new Vector2(-18.8f, -1.45f), new Vector2(-15f, -1.45f));
            Check("routeA: locked roof door blocks the doorway", Player.transform.position.x < -18.1f, Player.transform.position.ToString("F2"));
            Use(EvacKeys.RoofDoor);   // 열쇠 없이 → 잠김 안내
            Check("routeA: roof door stays locked without key", By<InteractableObject>(EvacKeys.RoofDoor) != null && !InventorySystem.Instance.Has(EvacKeys.ItemRoofKey));
            Use(EvacKeys.KeyBox);
            Check("routeA: key box gives roof key", InventorySystem.Instance.Has(EvacKeys.ItemRoofKey));
            Use(EvacKeys.RoofDoor);
            Check("routeA: roof key unlocks door", !InventorySystem.Instance.Has(EvacKeys.ItemRoofKey));
            yield return Walk(3f, new Vector2(-15f, -1.45f), new Vector2(-2f, 7.3f));
            Check("routeA: walked out onto the real roof", walkInfo == null && Player.transform.position.x > -10f && Mathf.Abs(Player.transform.position.y - 33f) < 0.3f, walkInfo ?? Player.transform.position.ToString("F2"));
            yield return Wait(1.0f);
            Check("routeA: grandmother followed up the stairs", gm.State == GrandmaState.FollowingPlayer && gm.transform.position.y > 30f, $"state={gm.State} pos={gm.transform.position:F1}");
            Use(EvacKeys.RoofSignal);
            bool ended = false;
            yield return WaitUntil(() => DE.HasEnded, 25f, r => ended = r);
            Check("routeA: rescue → hidden ending (grandmother accompanied)", ended && DE.LastEndingId == EvacKeys.EndingHidden, "ending=" + DE.LastEndingId);
            Check("routeA: base route ending = rooftop", ScenarioFlags.GetText("ending_base_id") == EvacKeys.EndingRooftop, ScenarioFlags.GetText("ending_base_id"));
        }

        // ───────── 루트 B: 경량칸막이 + 히든 엔딩 ─────────
        private IEnumerator RouteB()
        {
            yield return LoadFresh();
            Jump(4, hot: true, blocked: false, early: false);
            yield return Wait(0.5f);
            Act4_Evacuation a4 = FindFirstObjectByType<Act4_Evacuation>();
            Check("routeB: options allow B when handle hot", a4.Options.b && !a4.Options.a);
            Check("routeB: grandmother fallen in 1003", GrandmotherNpc.Instance.State == GrandmaState.Fallen, GrandmotherNpc.Instance.State.ToString());
            Give("hammer");
            PartitionBreakable pb = FindFirstObjectByType<PartitionBreakable>(FindObjectsInactive.Include);
            InteractableObject panelObj = By<InteractableObject>(EvacKeys.LightPartition);
            for (int i = 0; i < 3; i++) { panelObj.TryInteract(null); yield return Wait(0.5f); }
            Check("routeB: partition broken after hammer hits", pb.IsBroken, $"hits={pb.Hits}");
            Check("routeB: route committed B", a4.CurrentRoute == Act4_Evacuation.Route.B);
            TeleportTo(new Vector3(-2.2f, 0.02f, 3.8f), 0f);
            GrandmotherNpc.Instance.TryInteract(null);
            Check("routeB: grandmother lifted → follows", GrandmotherNpc.Instance.State == GrandmaState.FollowingPlayer);
            Use(EvacKeys.Door1003Inside);
            bool ended = false;
            yield return WaitUntil(() => DE.HasEnded, 20f, r => ended = r);
            Check("routeB: hidden ending (grandmother accompanied)", ended && DE.LastEndingId == EvacKeys.EndingHidden, "ending=" + DE.LastEndingId);
            Check("routeB: base route ending remembered", ScenarioFlags.GetText("ending_base_id") == EvacKeys.EndingPartition, ScenarioFlags.GetText("ending_base_id"));
        }

        // ───────── 루트 D: 하강 (계단탑을 걸어 1층 출구 → 밖 집결지) ─────────
        private IEnumerator RouteD()
        {
            yield return LoadFresh();
            Jump(4, hot: false, blocked: false, early: true);
            yield return Wait(0.4f);
            Act4_Evacuation a4 = FindFirstObjectByType<Act4_Evacuation>();
            Check("routeD: options allow D after early fire-door success", a4.Options.d);
            TeleportTo(new Vector3(-15.6f, 0.02f, -1.6f), 270f);
            yield return Walk(3f, new Vector2(-18.8f, -1.6f), new Vector2(-18.8f, -2.4f));
            for (int f = 10; f >= 2 && walkInfo == null; f--)
            {
                yield return Walk(3f, DownOneFloor);
                if (f == 10)
                {
                    Check("routeD: walking down the tower commits D", a4.CurrentRoute == Act4_Evacuation.Route.D, a4.CurrentRoute.ToString());
                    Check("routeD: wall-hugging slows player", Mathf.Abs(Player.ScenarioSpeedMultiplier - GameTimingConfig.Current.descentSpeedMultiplier) < 0.01f, $"mult={Player.ScenarioSpeedMultiplier:0.00}");
                }
            }
            Check("routeD: walked down to 1F (y -27)", walkInfo == null && Mathf.Abs(Player.transform.position.y + 27f) < 0.3f, walkInfo ?? Player.transform.position.ToString("F2"));
            yield return Walk(3f, new Vector2(-23f, -2.4f), new Vector2(-23f, -1.6f), new Vector2(-27f, -1.6f), new Vector2(-38f, -1f));
            Check("routeD: out of the exit onto the ground", walkInfo == null && Mathf.Abs(Player.transform.position.y + 28.5f) < 0.3f, walkInfo ?? Player.transform.position.ToString("F2"));
            // 건물 밖은 격리 구역: 집 안 가스가 남아 있어도 체감 가스 0 (어지러움 없음)
            HazardManager.Instance.SetGas(0.8f);
            Check("gas: house gas does not reach the player outside (no dizziness)", HazardManager.Instance.PlayerGas < 0.01f, $"playerGas={HazardManager.Instance.PlayerGas:0.00}");
            HazardManager.Instance.SetGas(0f);
            yield return Wait(0.5f);
            Check("routeD: speed restored at the assembly point", Mathf.Approximately(Player.ScenarioSpeedMultiplier, 1f), $"mult={Player.ScenarioSpeedMultiplier:0.00}");
            bool ended = false;
            yield return WaitUntil(() => DE.HasEnded, 20f, r => ended = r);
            Check("routeD: assembly → descent ending", ended && DE.LastEndingId == EvacKeys.EndingDescent, "ending=" + DE.LastEndingId);
        }

        // ───────── 엘리베이터 ─────────
        private static ElevatorController Ctl => ElevatorController.Instance;

        private IEnumerator ElevatorRandom()
        {
            var cfg = ScriptableObject.CreateInstance<ElevatorHazardConfig>();
            int a = 0, b = 0;
            for (int i = 0; i < 400; i++) { if (ElevatorScenarioSelector.Roll(cfg) == ElevatorScenario.A) a++; else b++; }
            Check("elevator: A/B both occur with ~50:50 weights", a > 120 && b > 120, $"A={a} B={b}");
            yield return null;
        }

        private IEnumerator CallAndWait(ElevatorState want, float timeout = 15f)
        {
            Use("elevator_call_button");
            bool ok = false;
            yield return WaitUntil(() => Ctl.State == want, timeout, r => ok = r);
            Check($"elevator: call → {want}", ok, Ctl.State.ToString());
        }

        private IEnumerator ElevatorNormal()
        {
            yield return LoadFresh();
            Check("elevator: fresh run has no scenario decided", ElevatorHazardSystem.Instance.Scenario == ElevatorScenario.None);
            TeleportTo(new Vector3(-1.5f, 0.02f, -1.0f), 180f);
            yield return CallAndWait(ElevatorState.DoorOpen);
            Check("elevator(normal): no scenario rolled before fire", ElevatorHazardSystem.Instance.Scenario == ElevatorScenario.None);
            Use("elevator_cabin");
            yield return WaitUntil(() => Ctl.State == ElevatorState.Boarded && Player.transform.position.x < -90f, 6f);
            Check("elevator(normal): boarded → inside cabin", Player.transform.position.x < -90f, $"x={Player.transform.position.x:0.0}");
            Use("elevator_btn_floor_14");
            Check("elevator(normal): floor button lights", By<ElevatorButton>("elevator_btn_floor_14").IsLit);
            yield return WaitUntil(() => Ctl.State == ElevatorState.Moving, 3f);
            yield return WaitUntil(() => Ctl.CurrentFloor == 14, 10f);
            Check("elevator(normal): display travels 10→14", Ctl.CurrentFloor == 14);
            yield return WaitUntil(() => Ctl.State == ElevatorState.Idle && Player.transform.position.x > -20f, 15f);
            Check("elevator(normal): arrives and returns to 10F corridor", Ctl.State == ElevatorState.Idle && Player.transform.position.x > -5f && Player.transform.position.x < 0f, $"state={Ctl.State} pos={Player.transform.position}");
            Check("elevator(normal): player alive", !DE.HasEnded);
        }

        private IEnumerator ElevatorA(bool pressFloor)
        {
            yield return LoadFresh();
            ScenarioFlags.Set(ElevatorHazardSystem.FireModeFlag, true);
            ElevatorHazardSystem.Instance.DebugForceScenario(ElevatorScenario.A);
            TeleportTo(new Vector3(-1.5f, 0.02f, -1.0f), 180f);
            yield return CallAndWait(ElevatorState.DoorOpen);
            Use("elevator_btn_floor_10");   // 문 밖에서는 내부 버튼이 아니므로 영향 없어야 한다 (호출 버튼 재호출과 동일하게 무시)
            Use("elevator_call_button");
            Check("elevator(A): scenario stays A on re-call", ElevatorHazardSystem.Instance.Scenario == ElevatorScenario.A);
            Use("elevator_cabin");
            yield return WaitUntil(() => Ctl.State == ElevatorState.Boarded, 6f);
            if (pressFloor) { Use("elevator_btn_floor_20"); }
            bool stalled = false;
            yield return WaitUntil(() => Ctl.State == ElevatorState.Stalled, 20f, r => stalled = r);
            Check($"elevator(A, press={pressFloor}): pop → stalled", stalled, Ctl.State.ToString());
            Use("elevator_btn_floor_05"); Use("elevator_btn_open"); Use("elevator_btn_alarm");
            Check("elevator(A): buttons do nothing while stalled", Ctl.State == ElevatorState.Stalled || Ctl.State == ElevatorState.Smoke);
            bool smoke = false;
            yield return WaitUntil(() => Ctl.State == ElevatorState.Smoke, 10f, r => smoke = r);
            Check($"elevator(A, press={pressFloor}): smoke enters", smoke);
            bool died = false;
            yield return WaitUntil(() => DE.HasEnded, 40f, r => died = r);
            Check($"elevator(A, press={pressFloor}): suffocation death", died && DE.LastDeathReason == DeathReason.ElevatorStallSmoke, "reason=" + DE.LastDeathReason);
        }

        private IEnumerator ElevatorB(bool near)
        {
            yield return LoadFresh();
            ScenarioFlags.Set(ElevatorHazardSystem.FireModeFlag, true);
            ElevatorHazardSystem.Instance.DebugForceScenario(ElevatorScenario.B);
            TeleportTo(near ? new Vector3(-1.5f, 0.02f, -1.0f) : new Vector3(5.5f, 0.02f, -1.0f), 180f);
            Use("elevator_call_button");
            bool done = false;
            yield return WaitUntil(() => Ctl.State == ElevatorState.Burned || DE.HasEnded, 15f, r => done = r);
            Check($"elevator(B, near={near}): door opens into blast", done);
            if (near)
            {
                yield return WaitUntil(() => DE.HasEnded, 6f);
                Check("elevator(B near): fireball death", DE.HasEnded && DE.LastDeathReason == DeathReason.ElevatorFireball, "reason=" + DE.LastDeathReason);
            }
            else
            {
                yield return Wait(1.0f);
                Check("elevator(B far): survives the blast", !DE.HasEnded);
                FireSource f = null; foreach (FireSource s in FireSource.All) if (s != null && s.Id == "fire_elevator") f = s;
                Check("elevator(B far): fire spreads into corridor", f != null && f.IsLit);
            }
        }

        // ───────── Act 4 타임아웃 사망 ─────────
        private IEnumerator Act4Timeout()
        {
            yield return LoadFresh();
            Jump(4, hot: true, blocked: false, early: false);
            // 연기 질식이 먼저 죽이지 않도록 불을 모두 끄고 연기를 없앤다 (여기서는 타임아웃 사망만 확인)
            foreach (FireSource f in FireSource.All) if (f != null && f.IsLit) f.Extinguish();
            if (FireManager.Instance != null) FireManager.Instance.SmokeFloor = 0f;
            if (HazardManager.Instance != null) HazardManager.Instance.SetSmoke(0f);
            bool died = false;
            yield return WaitUntil(() => DE.HasEnded, 45f, r => died = r);
            Check("act4: no route chosen → ExitTimeout death with feedback", died && DE.LastDeathReason == DeathReason.ExitTimeout, "reason=" + DE.LastDeathReason);
        }
    }
}
#endif
