using System.Collections;
using GameCore;
using UnityEngine;

namespace GameGameplay
{
    /// <summary>Act 4 루트별 로직 (A 옥상 / B 경량칸막이 / C 대피공간 / D 계단 하강). 공통 흐름은 Act4_Evacuation.cs</summary>
    public partial class Act4_Evacuation
    {
        // ═════════════════════ 루트 A: 옥상 ═════════════════════
        [Header("루트 A — 옥상")]
        [SerializeField] private ToggleInteractable fireDoor14;
        [SerializeField] private ToggleInteractable fireDoor17;
        [SerializeField] private HazardZone zoneLanding14;
        [SerializeField] private HazardZone zoneLanding17;
        [SerializeField] private HazardZone zoneLanding20;
        [SerializeField, Tooltip("잠긴 옥상 출입문 오브젝트 (열쇠로 열면 렌더러/콜라이더가 꺼진다)")] private GameObject roofDoorObject;
        [SerializeField, Tooltip("비상 열쇠함의 유리 (깨면 숨김)")] private GameObject keyBoxGlass;
        [SerializeField] private ParticleSystem keyShards;
        [SerializeField] private AudioSource glassBreakAudio;
        [SerializeField] private ItemData roofKeyItem;
        [SerializeField] private GameObject helicopter;
        [SerializeField] private Transform heliStart;
        [SerializeField] private Transform heliEnd;
        [SerializeField] private GameObject roofLadder;
        [SerializeField, Tooltip("구조 신호 후 올라오는 고가사다리 (시작 스케일 → 1)")] private Transform roofLadderPivot;
        [SerializeField] private AudioSource rescueArrivalAudio;

        private float arrive14 = -1f, arrive17 = -1f, arrive20 = -1f;
        private float smoke14, smoke17, smoke20;
        private bool keyTaken, roofOpen, signaled;

        private void ResolveRouteRefs()
        {
            if (fireDoor14 == null) fireDoor14 = EvacDirector.FindById<ToggleInteractable>(EvacKeys.FireDoor14);
            if (fireDoor17 == null) fireDoor17 = EvacDirector.FindById<ToggleInteractable>(EvacKeys.FireDoor17);
            if (zoneLanding14 == null) zoneLanding14 = EvacDirector.FindZone(EvacKeys.ZoneLanding14);
            if (zoneLanding17 == null) zoneLanding17 = EvacDirector.FindZone(EvacKeys.ZoneLanding17);
            if (zoneLanding20 == null) zoneLanding20 = EvacDirector.FindZone(EvacKeys.ZoneLanding20);
            if (partition == null) partition = FindFirstObjectByType<PartitionBreakable>(FindObjectsInactive.Include);
            if (zone1003 == null) zone1003 = EvacDirector.FindZone(EvacKeys.Zone1003);
            if (shelterSeal == null) shelterSeal = ShelterSealSystem.Instance;
            if (outdoor == null) outdoor = OutdoorWorldController.Instance;
            if (descentZones == null || descentZones.Length == 0)
                descentZones = new[] { EvacDirector.FindZone(EvacKeys.ZoneDescent1), EvacDirector.FindZone(EvacKeys.ZoneDescent2), EvacDirector.FindZone(EvacKeys.ZoneDescent3) };

            // 계단참/1003호/하강 구간은 집 전체 연기와 별개의 격리 구역
            foreach (HazardZone z in new[] { zoneLanding14, zoneLanding17, zoneLanding20, zone1003 }) if (z != null) z.Isolated = true;
            foreach (HazardZone z in descentZones) if (z != null) z.Isolated = true;
        }

        private void BeginRouteA()
        {
            Add("act4_a_stairs");
            EventBus.ShowScent("아래층 연기를 피해 비상계단을 걸어서 옥상까지 올라가자. 열려 있는 방화문은 닫아야 연기가 따라오지 않는다.");
            CheckLandingProgress();
        }

        /// <summary>계단탑에서 실제로 올라온 높이로 14층 / 17층 / 옥상 출입문(20층 위) 도착을 판정한다</summary>
        private void CheckLandingProgress()
        {
            if (player == null) return;
            Vector3 p = player.transform.position;
            if (!EvacTower.Contains(p) && p.y < EvacTower.RoofY - 0.5f) return;
            int f = EvacTower.FloorOf(p.y);
            if (arrive14 < 0f && f >= 14) ArriveLanding(14);
            if (arrive17 < 0f && f >= 17) ArriveLanding(17);
            if (arrive20 < 0f && p.y >= EvacTower.RoofY - 0.5f) ArriveLanding(20);
        }

        private void ArriveLanding(int floor)
        {
            if (EvacDirector.Instance != null) EvacDirector.Instance.SetAmbientBright(false);
            if (floor == 14)
            {
                arrive14 = Now;
                Done("act4_a_stairs");
                Add("act4_a_close14");
                EventBus.ShowScent("14층 방화문이 열려 있다. 아래에서 올라온 연기가 이쪽으로 따라온다. 닫아야 한다.");
            }
            else if (floor == 17)
            {
                arrive17 = Now;
                Add("act4_a_close17");
                EventBus.ShowScent("17층 방화문도 열려 있다.");
            }
            else
            {
                arrive20 = Now;
                Add("act4_a_key");
                Add("act4_a_roof");
                EventBus.ShowScent("20층 위 옥상 출입문. 비상문 자동개폐장치가 고장 나 굳게 잠겨 있다. 옆 벽에 비상 열쇠함이 보인다.");
            }
        }

        private void HandleRouteA(ScenarioEvent e)
        {
            if (e.Type == ScenarioEventType.Toggled && !e.State)
            {
                if (e.SourceId == EvacKeys.FireDoor14) { Done("act4_a_close14"); MarkFireDoorManaged(); EventBus.ShowMessage("14층 방화문을 닫았다. 연기가 막힌다."); }
                else if (e.SourceId == EvacKeys.FireDoor17) { Done("act4_a_close17"); MarkFireDoorManaged(); EventBus.ShowMessage("17층 방화문을 닫았다."); }
            }
            else if (e.Type == ScenarioEventType.Interacted)
            {
                if (e.SourceId == EvacKeys.KeyBox) BreakKeyBox();
                else if (e.SourceId == EvacKeys.RoofDoor) TryOpenRoofDoor();
                else if (e.SourceId == EvacKeys.RoofSignal) StartRooftopRescue();
            }
            else if (e.Type == ScenarioEventType.ZoneEntered)
            {
                if (e.SourceId == "zone_roof" && EvacDirector.Instance != null) EvacDirector.Instance.SetAmbientBright(true);
                else if (e.SourceId == EvacKeys.ZoneLanding20 && EvacDirector.Instance != null) EvacDirector.Instance.SetAmbientBright(false);
            }
        }

        private void UpdateRouteA()
        {
            CheckLandingProgress();
            float dt = Time.deltaTime;
            bool open14 = fireDoor14 != null && fireDoor14.IsOn, open17 = fireDoor17 != null && fireDoor17.IsOn;
            float chase = T.fireDoorChaseSeconds;
            // 열려 있는 방화문 → 일정 시간 뒤 연기가 따라 올라와 계단참이 차오른다 (닫으면 가라앉는다)
            smoke14 = Chase(smoke14, open14 && arrive14 >= 0f && Now - arrive14 > chase, dt);
            smoke17 = Chase(smoke17, open17 && arrive17 >= 0f && Now - arrive17 > chase, dt);
            smoke20 = Chase(smoke20, (open14 || open17) && arrive20 >= 0f && Now - arrive20 > chase * 0.6f, dt);
            if (zoneLanding14 != null) zoneLanding14.SetSmoke(smoke14);
            if (zoneLanding17 != null) zoneLanding17.SetSmoke(smoke17);
            if (zoneLanding20 != null) zoneLanding20.SetSmoke(smoke20);
        }

        private static float Chase(float v, bool rising, float dt)
        {
            float rise = GameTimingConfig.Current.landingSmokeRisePerSecond;
            return rising ? Mathf.Min(0.9f, v + rise * dt) : Mathf.Max(0f, v - 0.08f * dt);
        }

        private void BreakKeyBox()
        {
            if (keyTaken) return;
            InventorySystem inv = InventorySystem.Instance;
            if (inv == null || roofKeyItem == null) return;
            if (!inv.TryAdd(roofKeyItem)) { EventBus.ShowMessage("가방이 가득 찼다. 쓰지 않는 물건을 정리하자."); return; }   // ItemAcquired 이벤트 발행
            keyTaken = true;
            ScenarioFlags.Set(EvacKeys.FlagRoofKey, true);
            if (keyShards != null) keyShards.Emit(40);
            if (glassBreakAudio != null && glassBreakAudio.clip != null) glassBreakAudio.Play();
            Hide(keyBoxGlass);
            if (player != null) player.Shake(0.04f, 0.3f);
            Done("act4_a_key");
            EventBus.ShowMessage("유리를 깨고 옥상 열쇠를 꺼냈다.");
            TriggerInteractable box = EvacDirector.FindById<TriggerInteractable>(EvacKeys.KeyBox);
            if (box != null) box.Interactable = false;
        }

        private void TryOpenRoofDoor()
        {
            if (roofOpen) return;
            InventorySystem inv = InventorySystem.Instance;
            ItemData key = inv != null ? inv.Find(EvacKeys.ItemRoofKey) : null;
            if (key == null) { EventBus.ShowMessage("옥상 문이 잠겨 있다. 열쇠가 필요하다. 옆의 비상 열쇠함 유리를 깨자."); return; }
            inv.Remove(key);
            roofOpen = true;
            if (roofDoorObject != null)
            {
                foreach (Renderer r in roofDoorObject.GetComponentsInChildren<Renderer>()) r.enabled = false;
                foreach (Collider c in roofDoorObject.GetComponentsInChildren<Collider>()) c.enabled = false;
            }
            EventBus.ShowMessage("열쇠로 옥상 문을 열었다. 바깥 공기가 밀려든다!");
        }

        private void StartRooftopRescue()
        {
            if (signaled) return;
            signaled = true;
            Done("act4_a_roof");
            EventBus.ShowMessage("두 팔을 크게 흔들어 구조를 요청했다!");
            StartCoroutine(RooftopArrival());
        }

        private IEnumerator RooftopArrival()
        {
            EventBus.ShowSubtitle("멀리서 헬기 소리가 점점 가까워진다.", T.rooftopArrivalSeconds * 0.8f);
            if (rescueArrivalAudio != null && rescueArrivalAudio.clip != null) rescueArrivalAudio.Play();
            Show(helicopter);
            Show(roofLadder);
            float dur = Mathf.Max(0.5f, T.rooftopArrivalSeconds);
            for (float t = 0f; t < 1f; t += Time.deltaTime / dur)
            {
                float k = Mathf.SmoothStep(0f, 1f, t);
                if (helicopter != null && heliStart != null && heliEnd != null) helicopter.transform.position = Vector3.Lerp(heliStart.position, heliEnd.position, k);
                if (roofLadderPivot != null) roofLadderPivot.localScale = new Vector3(1f, Mathf.Max(0.02f, k), 1f);
                yield return null;
            }
            yield return new WaitForSeconds(0.8f);
            FinishWithEnding(EvacKeys.EndingRooftop);
        }

        // ═════════════════════ 루트 B: 경량칸막이 ═════════════════════
        [Header("루트 B — 경량칸막이")]
        [SerializeField] private PartitionBreakable partition;
        [SerializeField, Tooltip("베란다 화분·짐 상자 (id: flower_pot / balcony_pot_2 / balcony_storage_box)")] private RemovableInteractable[] balconyClearables;
        [SerializeField] private HazardZone zone1003;

        private bool bClearDone, bBrokenDone, bNeighborDone, bExitStarted;

        private void BeginRouteB()
        {
            Add("act4_b_clear");
            Add("act4_b_break");
            Add("act4_b_neighbor");
            Add("act4_b_exit");
            if (grandmother != null && (grandmother.State == GrandmaState.Hidden || grandmother.State == GrandmaState.AtHome) && grandmotherFallenPoint != null)
                grandmother.BeginFallen(grandmotherFallenPoint.position, grandmotherFallenPoint.eulerAngles.y);
            EventBus.ShowScent("얇은 석고보드 칸막이 너머는 옆집(1003호) 베란다다. 망치가 있으면 더 빨리 부술 수 있다.");
            UpdateRouteB();
        }

        private void HandleRouteB(ScenarioEvent e)
        {
            if (e.Type == ScenarioEventType.Custom && e.SourceId == "partition_broken")
            {
                Done("act4_b_break");
                EventBus.ShowSubtitle("옆집 안에서 기침 소리가 들린다. 연기가 자욱하다.", 4f);
            }
            else if (e.Type == ScenarioEventType.ZoneEntered && e.SourceId == EvacKeys.Zone1003)
                EventBus.ShowScent("1003호 안은 연기로 가득하다. 거실 바닥에 누군가 쓰러져 있다.");
            else if (e.Type == ScenarioEventType.Interacted && e.SourceId == EvacKeys.Door1003Inside)
                RouteBExit();
        }

        private void UpdateRouteB()
        {
            if (!bClearDone && balconyClearables != null && balconyClearables.Length > 0)
            {
                bool all = true;
                foreach (RemovableInteractable r in balconyClearables) if (r != null && !r.IsRemoved) all = false;
                if (all) { bClearDone = true; Done("act4_b_clear"); EventBus.ShowMessage("베란다가 정리되어 칸막이 앞이 비었다."); }
            }
            if (!bNeighborDone && grandmother != null && grandmother.State == GrandmaState.FollowingPlayer)
            {
                bNeighborDone = true;
                Done("act4_b_neighbor");
            }
        }

        private void RouteBExit()
        {
            if (bExitStarted) return;
            bExitStarted = true;
            Done("act4_b_exit");
            Travel(stairRoomSpawn, "1003호 현관을 열고 복도로 나왔다. 연기가 자욱한 복도를 낮게 숙여 비상계단까지 이동한다…", Mathf.Max(1.5f, T.routeBCorridorRunSeconds), ApplyCorridorRunSmoke);
            StartCoroutine(FinishAfter(Mathf.Max(1.5f, T.routeBCorridorRunSeconds) + 0.6f, EvacKeys.EndingPartition));
        }

        /// <summary>압축된 복도 이동 중 들이마신 연기: 복도 연기 × 수건(0.35) — 젖은 수건 없이 달리면 호흡이 꽤 깎인다</summary>
        private void ApplyCorridorRunSmoke()
        {
            PlayerVitals v = player != null ? player.GetComponent<PlayerVitals>() : null;
            HazardZone corridor = EvacDirector.FindZone(EvacKeys.ZoneCorridor);
            if (v == null || corridor == null) return;
            InventorySystem inv = InventorySystem.Instance;
            bool towel = inv != null && inv.Find(EvacKeys.ItemWetTowel) != null && inv.IsEquipped(inv.Find(EvacKeys.ItemWetTowel));
            float loss = corridor.SmokeLevel * 40f * (towel ? 0.35f : 1f);
            if (loss > 0.5f) v.Modify(-loss);
        }

        // ═════════════════════ 루트 C: 대피공간 농성 ═════════════════════
        [Header("루트 C — 대피공간")]
        [SerializeField] private ShelterSealSystem shelterSeal;
        [SerializeField] private ToggleInteractable shelterWindow;
        [SerializeField] private GameObject rescueLadder;
        [SerializeField] private Transform rescueLadderPivot;

        private bool cDoorDone, cSealDone, cWindowDone, cCallDone, cArrived;
        private float cFullPrepAt = -1f;   // 방화문 닫기 + 4면 밀봉 + 창문 열기 + 119 정확 신고를 모두 갖춘 시각 (하나라도 풀면 -1)
        private int lastHintSecond = 999;
        private float cMissingHintTimer = 4f;

        private void BeginRouteC()
        {
            Add("act4_c_door");
            Add("act4_c_seal");
            Add("act4_c_window");
            Add("act4_c_call");
            Add("act4_c_wait");
            if (shelterWindow == null) shelterWindow = EvacDirector.FindById<ToggleInteractable>(EvacKeys.ShelterWindow);
            EventBus.ShowScent("대피공간은 방화문과 벽으로 막혀 있다. 문틈을 막고, 창문을 열어 환기하고, 119 에 위치를 알리자.");
        }

        private void HandleRouteC(ScenarioEvent e) { }

        private void UpdateRouteC()
        {
            if (shelterSeal == null) return;
            if (!cDoorDone && shelterSeal.DoorClosed && PlayerIn(EvacKeys.ZoneShelter)) { cDoorDone = true; Done("act4_c_door"); MarkFireDoorManaged(); }
            if (!cSealDone && shelterSeal.SealedSides >= 4) { cSealDone = true; Done("act4_c_seal"); EventBus.ShowMessage("문틈을 모두 막았다."); }
            if (!cWindowDone && shelterWindow != null && shelterWindow.IsOn) { cWindowDone = true; Done("act4_c_window"); EventBus.ShowMessage("창문을 열자 신선한 바깥 공기가 들어온다."); }
            if (!cCallDone && Call119Controller.Instance != null && Call119Controller.Instance.HasCalled) { cCallDone = true; Done("act4_c_call"); }
            Record(EvacKeys.RecSealRatio, shelterSeal.SealRatio);

            // 고가사다리차 출동 조건 (고정): 방화문 닫기 + 문틈 젖은 수건 2면·청테이프 2면 + 대피공간 창문 열기 + 119 신고 (복도에 나갔었는지는 무관)
            // 조건을 갖춘 순간 출동해 shelterFullPrepRescueSeconds 안에 구조된다
            bool full = shelterSeal.LadderReady;
            if (cArrived) return;
            if (full && cFullPrepAt < 0f)
            {
                cFullPrepAt = Now;
                lastHintSecond = 999;
                EventBus.ShowMessage($"119 구조대가 출동했다. 고가사다리차가 약 {Mathf.RoundToInt(T.shelterFullPrepRescueSeconds)}초 안에 창문 앞에 도착한다. 낮은 자세로 버티자.");
            }
            else if (!full)
            {
                if (cFullPrepAt >= 0f) EventBus.ShowMessage("대피공간 준비가 풀렸다. 방화문을 닫고 문틈을 막고 창문을 열어 두어야 고가사다리차가 올 수 있다.");
                cFullPrepAt = -1f;
                cMissingHintTimer -= Time.deltaTime;
                if (cMissingHintTimer <= 0f && PlayerIn(EvacKeys.ZoneShelter))
                {
                    cMissingHintTimer = 20f;
                    EventBus.ShowScent(MissingShelterPrep());
                }
                return;   // 준비가 안 되면 사다리차는 오지 않는다
            }

            float eta = RescueEta();
            float remaining = eta - Now;
            int sec = Mathf.CeilToInt(Mathf.Max(0f, remaining));
            int[] marks = { 30, 15, 5 };
            foreach (int m in marks)
                if (sec <= m && lastHintSecond > m) { lastHintSecond = sec; EventBus.ShowMessage($"구조대 도착까지 약 {m}초. 낮은 자세로 숨을 아끼자."); }

            if (remaining <= 0f)
            {
                cArrived = true;
                Done("act4_c_wait");
                StartCoroutine(LadderArrival());
            }
        }

        /// <summary>대피공간 준비에서 아직 빠진 것 안내</summary>
        private string MissingShelterPrep()
        {
            var miss = new System.Collections.Generic.List<string>();
            if (!shelterSeal.DoorClosed) miss.Add("방화문 닫기");
            if (shelterSeal.TowelSides < 2) miss.Add($"젖은 수건으로 문틈 막기({shelterSeal.TowelSides}/2)");
            if (shelterSeal.TapeSides < 2) miss.Add($"청테이프로 문틈 막기({shelterSeal.TapeSides}/2)");
            if (!shelterSeal.WindowOpen) miss.Add("창문 열기");
            if (Call119Controller.Instance == null || !Call119Controller.Instance.HasCalled) miss.Add("119 신고");
            return "고가사다리차가 출동하려면: " + string.Join(", ", miss);
        }

        // 대피공간 창문 (빌더 MainMenuBuilder.ApartmentLevel: 동쪽 외벽 x=AptW 6.6, 창 중심 z 8.2, 창턱 1.1m, 10층 바닥 y 0)
        private const float ShelterWallX = 6.6f, ShelterWindowZ = 8.2f, ShelterSillY = 1.1f;
        private AerialLadderTruck ladderTruck;

        /// <summary>
        /// 건물(아래층) 동쪽 외벽선 x. 대피공간 창문(x 6.6) 밖은 10층 슬래브 턱이 이어지고, 아래층 외벽·위층 외벽은 x 10 에 있다
        /// (HouseStairwellBuilder BX1, SelfBuilding_Lower 콜라이더). 사다리가 이 선 안으로 들어오면 아래층 외벽을 뚫는다.
        /// </summary>
        private static float BuildingEastFaceX()
        {
            foreach (Collider c in FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (c.name == "SelfBuilding_Lower") return c.bounds.max.x;
            return 10f;
        }

        /// <summary>고가사다리차를 만든다: 바스켓이 대피공간 창문 정면, 건물 외벽선 바로 밖(10층 바닥 높이)에 붙도록 건물 동쪽 지면에 선다</summary>
        private AerialLadderTruck SpawnLadderTruck()
        {
            float z = shelterWindow != null ? shelterWindow.transform.position.z : ShelterWindowZ;
            if (Mathf.Abs(z - ShelterWindowZ) > 1f) z = ShelterWindowZ;
            float face = Mathf.Max(ShelterWallX + 0.2f, BuildingEastFaceX());
            var basketFloor = new Vector3(face + 0.1f + 0.6f, 0.02f, z);
            return AerialLadderTruck.Spawn(basketFloor, Vector3.left, EvacTower.GroundY);
        }

        /// <summary>
        /// 대피공간 창문에서 실제로 열린 틈의 중심 z. 미닫이 유리(Pane)는 절반만 밀려 열리므로 창 중심이 아니라 유리가 비켜난 쪽을 지나야
        /// 유리·벽을 뚫지 않는다 (틈 폭 약 0.4m).
        /// </summary>
        private float ShelterWindowGapZ()
        {
            float center = shelterWindow != null ? shelterWindow.transform.position.z : ShelterWindowZ;
            if (Mathf.Abs(center - ShelterWindowZ) > 1f) center = ShelterWindowZ;
            const float half = 0.4f;   // 창 폭 0.8m
            Transform pane = shelterWindow != null ? shelterWindow.transform.Find("Pane") : null;
            Renderer r = pane != null ? pane.GetComponent<Renderer>() : null;
            if (r == null) return center;
            float pMin = r.bounds.min.z, pMax = r.bounds.max.z;
            float lowGap = Mathf.Max(0f, pMin - (center - half)), highGap = Mathf.Max(0f, (center + half) - pMax);
            if (lowGap < 0.05f && highGap < 0.05f) return center;
            return lowGap >= highGap ? (center - half + pMin) * 0.5f : (pMax + center + half) * 0.5f;
        }

        private IEnumerator LadderArrival()
        {
            EventBus.ShowSubtitle("사이렌 소리와 함께 고가사다리차가 단지 안으로 들어온다!", 4f);
            if (rescueArrivalAudio != null && rescueArrivalAudio.clip != null) rescueArrivalAudio.Play();
            if (outdoor != null) outdoor.OnFireTruckArrive();
            Hide(rescueLadder);   // 예전 빌더의 단순 사다리는 쓰지 않는다
            if (ladderTruck == null) ladderTruck = SpawnLadderTruck();

            float total = Mathf.Max(3f, T.ladderArrivalSeconds);
            yield return ladderTruck.DriveIn(total * 0.36f);
            EventBus.ShowMessage("사다리차가 건물 옆에 멈춰 지지대를 내렸다. 사다리가 대피공간 창문을 향해 올라온다!");
            yield return ladderTruck.Deploy(total * 0.64f);

            // 대피공간 안에 있어야 구조된다 (밖에 있다면 돌아오도록 안내)
            if (!PlayerIn(EvacKeys.ZoneShelter)) EventBus.ShowMessage("사다리차 바스켓이 대피공간 창문 밖에 도착했다. 대피공간으로 돌아가자!");
            while (!PlayerIn(EvacKeys.ZoneShelter) && !GameFlow.IsEnded) yield return null;
            if (GameFlow.IsEnded) yield break;

            // 바스켓이 외벽선에 붙었다 — 구조대원이 내려 턱을 걸어 창문 앞까지 와서 손을 내민다.
            // [E] 로 손을 잡는다 (누르지 않아도 ladderExitAutoSeconds 뒤 구조대원이 직접 데려간다)
            float gapZ = ShelterWindowGapZ();
            yield return ladderTruck.ApproachWindow(new Vector3(ShelterWallX + 0.45f, 0f, gapZ));
            EventBus.ShowSubtitle("구조대원: 괜찮으세요? 창문 쪽으로 오세요, 제 손 잡으세요!", 4f);
            bool exit = false;
            Vector3 at = new Vector3(ShelterWallX - 0.25f, ShelterSillY + 0.5f, gapZ);
            LadderExitInteractable ex = LadderExitInteractable.Spawn(at, () => exit = true, "구조대원의 손 잡기");
            EventBus.ShowMessage("구조대원이 창문 안으로 손을 내밀었다. 창문 앞에서 [E] 로 손을 잡자.");
            for (float t = 0f; !exit && t < T.ladderExitAutoSeconds && !GameFlow.IsEnded; t += Time.deltaTime) yield return null;
            if (ex != null) Destroy(ex.gameObject);
            if (GameFlow.IsEnded) yield break;
            if (!exit) EventBus.ShowSubtitle("구조대원: 움직이기 힘드시면 그대로 계세요. 제가 붙잡겠습니다!", 2.5f);

            ScenarioFlags.Set(EvacKeys.FlagShelterRescue, true);
            yield return ladderTruck.RescuePlayer(player, new Vector3(ShelterWallX, ShelterSillY, gapZ));
            if (GameFlow.IsEnded) yield break;
            FinishWithEnding(EvacKeys.EndingShelter);
        }

        // ═════════════════════ 루트 D: 1층 하강 ═════════════════════
        [Header("루트 D — 계단 하강 / 외부 집결지")]
        [SerializeField, Tooltip("하강 3구간의 연기 구역 (zone_descent_1~3)")] private HazardZone[] descentZones;
        [SerializeField] private GameObject fireTruck;
        [SerializeField] private GameObject ambulance;
        [SerializeField] private OutdoorWorldController outdoor;
        [SerializeField, Tooltip("구간 연기 배율 (아래층일수록 연기가 옅다)")] private float[] stageSmokeFactor = { 1f, 0.85f, 0.55f };

        private int descentStage;       // 0 = 시작 전, 1~3 = 구간, 4 = 집결지
        private float shakeTimer, hintTimer;

        private void BeginRouteD()
        {
            Add("act4_d_down");
            bool smoky = ScenarioFlags.GetBool(EvacKeys.FlagStairDownBlocked);
            EventBus.ShowScent(smoky ? "계단에는 이미 연기가 가득하다. 몸을 낮추고 젖은 수건으로 입을 막고, 벽을 짚으며 1층까지 내려가자." : "연기가 올라오기 전이다. 낮은 자세로 벽을 짚으며 1층까지 내려가 건물 밖 집결지로 가자.");
            if (player != null) player.ScenarioSpeedMultiplier = T.descentSpeedMultiplier;   // 벽을 짚고 천천히
        }

        /// <summary>하강 구간 (계단탑 높이): 1 = 9~7층, 2 = 6~4층, 3 = 3~1층. 구간이 바뀔 때 호출</summary>
        private void EnterDescentStage(int stage)
        {
            descentStage = stage;
            if (player != null) player.ScenarioSpeedMultiplier = T.descentSpeedMultiplier;   // 벽을 짚고 천천히
            if (EvacDirector.Instance != null) EvacDirector.Instance.SetAmbientBright(false);
            if (stage == 3) EventBus.ShowMessage("3층… 조금만 더. 1층 출구로 나가면 건물 밖 집결지다.");
        }

        private void HandleRouteD(ScenarioEvent e)
        {
            if (e.Type == ScenarioEventType.ZoneEntered && e.SourceId == EvacKeys.ZoneAssembly) TryArriveAssembly();
        }

        private void TryArriveAssembly()
        {
            if (descentStage >= 4 || !PlayerIn(EvacKeys.ZoneAssembly)) return;
            descentStage = 4;
            ArriveAssemblyPoint();
        }

        private void ArriveAssemblyPoint()
        {
            if (player != null) player.ScenarioSpeedMultiplier = 1f;
            if (EvacDirector.Instance != null) EvacDirector.Instance.SetAmbientBright(true);
            Done("act4_d_down");
            Add("act4_d_assembly");
            Show(fireTruck);
            Show(ambulance);
            if (outdoor != null) outdoor.OnFireTruckArrive();   // 창밖 풍경의 소방차 도착 연출과 연동
            EventBus.ShowSubtitle("소방대원: 이쪽으로 오세요! 다치신 곳은 없으세요? 이웃분들도 모두 이쪽에 모여 계십니다.", 6f);
            StartCoroutine(FinishAfter(T.assemblyEndingDelay, EvacKeys.EndingDescent));
        }

        private void UpdateRouteD()
        {
            if (descentStage >= 4 || player == null) return;
            // 계단탑 높이로 구간 판정 (내려갈수록 올라간다, 되돌아 올라가도 구간은 유지)
            float y = player.transform.position.y;
            int stage = y > -0.5f ? 0 : y > -9.5f ? 1 : y > -18.5f ? 2 : 3;
            if (stage > descentStage) EnterDescentStage(stage);
            TryArriveAssembly();
            if (descentStage < 1 || descentStage > 3 || !EvacTower.Contains(player.transform.position)) return;
            float baseSmoke = StairSmoke(actStart);
            if (ScenarioFlags.GetBool(EvacKeys.FlagStairDownBlocked)) baseSmoke = Mathf.Max(baseSmoke, 0.6f);   // 연기 속을 알고 내려가는 경우
            for (int i = 0; i < descentZones.Length; i++)
            {
                if (descentZones[i] == null) continue;
                float f = stageSmokeFactor != null && i < stageSmokeFactor.Length ? stageSmokeFactor[i] : 1f;
                descentZones[i].SetSmoke(baseSmoke * f);
            }

            // 벽을 짚고 내려가는 느낌: 카메라 미세 흔들림
            shakeTimer -= Time.deltaTime;
            if (shakeTimer <= 0f && player != null) { shakeTimer = 0.7f; player.Shake(T.descentShakeAmplitude, 0.5f); }

            // 웅크리기 유도
            hintTimer -= Time.deltaTime;
            if (hintTimer <= 0f && baseSmoke > 0.25f && player != null && !player.IsCrouching)
            {
                hintTimer = 8f;
                EventBus.ShowScent("연기는 위로 모인다. 몸을 낮추고(Ctrl) 벽을 짚으며 내려가자.");
            }
        }

        // ═════════════════════ 공통 ═════════════════════
        private void UpdateAlways()
        {
            // 쓰러진 할머니가 있는 1003호 연기 (현관으로 못 나가는 판): 시간에 따라 차오른다
            if (zone1003 != null && ScenarioFlags.GetBool(EvacKeys.FlagHandleHot))
                zone1003.SetSmoke(Mathf.Min(0.65f, 0.12f + (Now - actStart) * 0.009f));
        }

        private IEnumerator FinishAfter(float seconds, string endingId)
        {
            yield return new WaitForSeconds(seconds);
            FinishWithEnding(endingId);
        }
    }
}
