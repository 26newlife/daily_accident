using System.Collections;
using System.Collections.Generic;
using GameCore;
using UnityEngine;
using P = GameGameplay.RescuePrims;

namespace GameGameplay
{
    /// <summary>
    /// 고가사다리차 (런타임 생성 모델 + 연출). 루트 C(대피공간) 구조에 쓴다.
    ///   차체: 운전석(유리창·경광등·"119"), 수납함 롤도어, 6륜, 아웃트리거 4개, 회전대
    ///   붐: 3단 신축 사다리(난간·발판), 유압 기립 실린더, 끝단에 수평을 유지하는 구조 바스켓(난간·출입문·작업등) + 구조대원
    /// 연출: DriveIn(단지 도로에서 들어와 정차) → Deploy(아웃트리거 → 선회 → 기립 → 신장, 바스켓이 창문 앞에 붙는다)
    ///      → RescuePlayer(구조대원이 손을 잡아 창문 밖 바스켓으로 옮기고 산소마스크·안전고리 → 붐을 접어 지상으로).
    /// 좌표: 로컬 +z 가 차량 정면(운전석), 원점은 지면 위 회전대 바로 아래가 아니라 차체 중심.
    /// </summary>
    public class AerialLadderTruck : MonoBehaviour
    {
        // ───────── 치수 ─────────
        private const float SectionLength = 10f;
        private const float SectionHeel = 1.0f;          // 붐 피벗 뒤로 튀어나온 길이
        private const float SectionSlideBase = 0.25f;     // 접힌 상태에서 다음 단이 앞으로 나와 있는 길이
        private const float MaxExtension = SectionLength - 1.2f;
        private const float TurntableZ = -3.0f;           // 회전대(차체 뒤쪽) 로컬 z
        private const float TurntableTopY = 3.2f;
        private const float BoomPivotY = 0.75f;           // 회전대 위 붐 피벗 높이
        private static readonly Vector3 TipOnBasket = new Vector3(0f, 0.25f, -0.65f);   // 바스켓 로컬에서 붐 끝이 붙는 점 (뒤쪽 아래)

        /// <summary>구조 연출(손 잡기 → 바스켓 → 하강 → 암전)에 걸리는 대략 시간(초). 스모크 테스트 한도 계산용</summary>
        public const float RescueSequenceSeconds = 30f;

        // ───────── 구성 ─────────
        private Transform yawPivot, elevPivot, midSection, flySection, basket, gateHinge, liftRam;
        private readonly List<Transform> wheels = new List<Transform>();
        private readonly List<Transform> outriggerBeams = new List<Transform>();
        private readonly List<Transform> outriggerJacks = new List<Transform>();
        private Light barRed, barBlue, basketLight;
        private Renderer barRedR, barBlueR;
        private Material redOn, redOff, blueOn, blueOff;
        private FirefighterFigure firefighter;

        // ───────── 자세 ─────────
        private Vector3 parkPos, heading;
        private float driveOffset, outrigger, yaw, elev, ext, gateOpen, flashT, wheelAngle;
        private float deployYaw, deployElev, deployExt;
        private const float RestYaw = 0f, RestElev = 1.5f;
        private const float LowerYaw = 180f, LowerElev = -16f;

        public Transform Basket => basket;
        public FirefighterFigure Firefighter => firefighter;
        public bool Deployed { get; private set; }

        /// <summary>basket 에 태운 대상(플레이어)과 바스켓 로컬 위치. LateUpdate 에서 자세를 적용한 뒤 따라 옮긴다</summary>
        public Transform Rider { get; set; }
        public Vector3 RiderLocal { get; set; }

        // ═════════════════════ 생성 ═════════════════════
        /// <summary>
        /// basketFloorTarget: 창문 앞에 바스켓 바닥 중심이 올 지점 (월드). towardBuilding: 바스켓에서 건물(창문) 쪽 수평 방향.
        /// standOff: 바스켓에서 회전대까지 수평 거리. 차량은 건물 벽과 나란히 선다.
        /// </summary>
        public static AerialLadderTruck Spawn(Vector3 basketFloorTarget, Vector3 towardBuilding, float groundY, float standOff = 7.2f)
        {
            towardBuilding.y = 0f; towardBuilding.Normalize();
            var go = new GameObject("AerialLadderTruck");
            var t = go.AddComponent<AerialLadderTruck>();
            t.heading = Vector3.Cross(towardBuilding, Vector3.up).normalized;   // 건물 벽과 나란히 (동쪽 벽이면 -z: 남쪽 도로에서 들어온다)
            Vector3 turntableGround = basketFloorTarget - towardBuilding * standOff; turntableGround.y = groundY;
            Quaternion rot = Quaternion.LookRotation(t.heading, Vector3.up);
            t.parkPos = turntableGround - rot * new Vector3(0f, 0f, TurntableZ);
            go.transform.SetPositionAndRotation(t.parkPos, rot);
            t.Build();
            t.SolveDeploy(basketFloorTarget, towardBuilding);
            t.yaw = RestYaw; t.elev = RestElev; t.ext = 0f;
            t.ClearParkingArea(groundY);
            t.ApplyPose();
            return t;
        }

        private void Build()
        {
            Material red = P.Mat(P.Hex("C8161D"), 0.55f, 0.1f);
            Material white = P.Mat(P.Hex("F3F4F6"), 0.5f);
            Material dark = P.Mat(P.Hex("23262B"), 0.3f, 0.2f);
            Material tire = P.Mat(P.Hex("141414"), 0.15f);
            Material hub = P.Mat(P.Hex("A7ADB5"), 0.7f, 0.8f);
            Material glass = P.Mat(P.Hex("1C2733"), 0.95f, 0.4f);
            Material steel = P.Mat(P.Hex("C7CCD3"), 0.75f, 0.85f);
            Material ladderMat = P.Mat(P.Hex("D9DDE2"), 0.7f, 0.8f);
            Material roller = P.Mat(P.Hex("B9BEC6"), 0.65f, 0.7f);
            Material yellow = P.Mat(P.Hex("F2C230"), 0.5f);
            Material headlight = P.Mat(Color.white, 0.9f, 0f, new Color(2.2f, 2.2f, 2f));
            Material tail = P.Mat(P.Hex("7A0000"), 0.8f, 0f, new Color(1.2f, 0.05f, 0.05f));
            redOn = P.Mat(P.Hex("FF2A2A"), 0.9f, 0f, new Color(4f, 0.2f, 0.15f));
            redOff = P.Mat(P.Hex("5A0A0A"), 0.9f);
            blueOn = P.Mat(P.Hex("2A5BFF"), 0.9f, 0f, new Color(0.2f, 0.6f, 4f));
            blueOff = P.Mat(P.Hex("0A1A4A"), 0.9f);

            Transform root = transform;
            // ── 섀시 · 바퀴 ──
            P.Box(root, "Chassis", new Vector3(0f, 0.95f, 0.4f), new Vector3(2.1f, 0.35f, 11.2f), dark);
            foreach (float z in new[] { 4.6f, -2.2f, -3.6f })
                foreach (float x in new[] { -1.12f, 1.12f })
                {
                    Transform w = P.Node(root, "Wheel", new Vector3(x, 0.55f, z));
                    P.Cyl(w, "Tire", Vector3.zero, 1.1f, 0.42f, Vector3.right, tire);
                    P.Cyl(w, "Hub", new Vector3(Mathf.Sign(x) * 0.12f, 0f, 0f), 0.6f, 0.2f, Vector3.right, hub);
                    P.Box(w, "Spoke", new Vector3(Mathf.Sign(x) * 0.22f, 0f, 0f), new Vector3(0.03f, 0.5f, 0.08f), dark);
                    wheels.Add(w);
                }
            foreach (float z in new[] { 4.6f, -2.9f })   // 펜더
                foreach (float x in new[] { -1.12f, 1.12f })
                    P.Box(root, "Fender", new Vector3(x, 1.18f, z), new Vector3(0.48f, 0.08f, z > 0f ? 1.3f : 2.6f), dark);

            // ── 운전석 ──
            Transform cab = P.Node(root, "Cab", new Vector3(0f, 0f, 5.15f));
            P.Box(cab, "Shell", new Vector3(0f, 2.05f, 0f), new Vector3(2.5f, 2.2f, 2.5f), red);
            P.Box(cab, "Roof", new Vector3(0f, 3.17f, -0.05f), new Vector3(2.4f, 0.06f, 2.35f), white);
            P.Box(cab, "Windshield", new Vector3(0f, 2.55f, 1.255f), new Vector3(2.25f, 0.95f, 0.03f), glass);
            foreach (float x in new[] { -1.255f, 1.255f })
            {
                P.Box(cab, "SideWindow", new Vector3(x, 2.55f, 0.45f), new Vector3(0.03f, 0.8f, 1.1f), glass);
                P.Box(cab, "RearWindow", new Vector3(x, 2.55f, -0.65f), new Vector3(0.03f, 0.8f, 0.8f), glass);
                P.Box(cab, "Stripe", new Vector3(x, 1.55f, 0f), new Vector3(0.03f, 0.14f, 2.5f), white);
                P.Box(cab, "Mirror", new Vector3(x * 1.15f, 2.5f, 1.05f), new Vector3(0.06f, 0.35f, 0.18f), dark);
                P.Box(cab, "Step", new Vector3(x * 0.98f, 0.85f, 0.3f), new Vector3(0.12f, 0.06f, 0.6f), steel);
                P.Label(cab, "119", new Vector3(x * 1.008f, 1.95f, 0.35f), Quaternion.Euler(0f, x > 0f ? 90f : -90f, 0f), 0.5f, Color.white);
            }
            P.Box(cab, "Grille", new Vector3(0f, 1.45f, 1.26f), new Vector3(1.4f, 0.55f, 0.03f), dark);
            P.Box(cab, "Bumper", new Vector3(0f, 0.85f, 1.35f), new Vector3(2.55f, 0.32f, 0.25f), steel);
            foreach (float x in new[] { -0.95f, 0.95f })
                P.Box(cab, "Headlight", new Vector3(x, 1.3f, 1.265f), new Vector3(0.32f, 0.2f, 0.03f), headlight);
            P.Box(cab, "FrontStripe", new Vector3(0f, 1.95f, 1.257f), new Vector3(2.4f, 0.12f, 0.02f), white);
            // 경광등 바 (빨강/파랑 교대)
            P.Box(cab, "LightBarBase", new Vector3(0f, 3.25f, 0.6f), new Vector3(1.9f, 0.1f, 0.35f), dark);
            barRedR = P.Box(cab, "LightBarRed", new Vector3(-0.5f, 3.38f, 0.6f), new Vector3(0.85f, 0.18f, 0.3f), redOn).GetComponent<Renderer>();
            barBlueR = P.Box(cab, "LightBarBlue", new Vector3(0.5f, 3.38f, 0.6f), new Vector3(0.85f, 0.18f, 0.3f), blueOff).GetComponent<Renderer>();
            barRed = PointLight(cab, new Vector3(-0.5f, 3.6f, 0.6f), new Color(1f, 0.12f, 0.1f));
            barBlue = PointLight(cab, new Vector3(0.5f, 3.6f, 0.6f), new Color(0.15f, 0.35f, 1f));

            // ── 후방 차체 (수납함) ──
            P.Box(root, "Body", new Vector3(0f, 1.95f, 0.2f), new Vector3(2.5f, 1.9f, 7.3f), red);
            P.Box(root, "BodyTop", new Vector3(0f, 2.93f, 0.2f), new Vector3(2.4f, 0.06f, 7.2f), steel);
            foreach (float x in new[] { -1.255f, 1.255f })
            {
                foreach (float z in new[] { -2.6f, -0.9f, 0.8f, 2.6f })
                {
                    P.Box(root, "RollDoor", new Vector3(x, 1.95f, z), new Vector3(0.03f, 1.35f, 1.45f), roller);
                    P.Box(root, "Handle", new Vector3(x * 1.01f, 1.35f, z), new Vector3(0.03f, 0.05f, 0.4f), dark);
                }
                P.Box(root, "BodyStripe", new Vector3(x * 1.004f, 1.12f, 0.2f), new Vector3(0.02f, 0.12f, 7.3f), yellow);
            }
            P.Box(root, "RearPanel", new Vector3(0f, 1.95f, -3.47f), new Vector3(2.4f, 1.7f, 0.05f), dark);
            foreach (float x in new[] { -1.0f, 1.0f })
                P.Box(root, "TailLight", new Vector3(x, 1.25f, -3.5f), new Vector3(0.3f, 0.18f, 0.03f), tail);
            P.Box(root, "RearLadderStep", new Vector3(0f, 0.75f, -3.6f), new Vector3(0.8f, 0.06f, 0.3f), steel);
            // 붐 받침대 (운전석 위)
            P.Box(root, "BoomRest", new Vector3(0f, 3.4f, 3.7f), new Vector3(0.9f, 0.9f, 0.2f), dark);

            // ── 아웃트리거 (지지대) ──
            foreach (float z in new[] { -3.3f, 2.9f })
                foreach (float s in new[] { -1f, 1f })
                {
                    Transform beam = P.Node(root, "OutriggerBeam", new Vector3(s * 0.4f, 1.0f, z));
                    P.Box(beam, "Beam", new Vector3(s * 0.6f, 0f, 0f), new Vector3(1.4f, 0.28f, 0.3f), yellow);
                    Transform jack = P.Node(beam, "Jack", new Vector3(s * 1.25f, 0f, 0f));
                    P.Cyl(jack, "Ram", new Vector3(0f, -0.3f, 0f), 0.16f, 0.6f, Vector3.up, steel);
                    P.Box(jack, "Pad", new Vector3(0f, -0.62f, 0f), new Vector3(0.5f, 0.06f, 0.5f), dark);
                    outriggerBeams.Add(beam); outriggerJacks.Add(jack);
                }

            // ── 회전대 · 붐 ──
            P.Cyl(root, "TurntableBase", new Vector3(0f, TurntableTopY - 0.15f, TurntableZ), 2.0f, 0.3f, Vector3.up, dark);
            yawPivot = P.Node(root, "Turntable", new Vector3(0f, TurntableTopY, TurntableZ));
            P.Cyl(yawPivot, "Ring", new Vector3(0f, 0.06f, 0f), 1.9f, 0.12f, Vector3.up, steel);
            P.Box(yawPivot, "Housing", new Vector3(0f, 0.38f, -0.2f), new Vector3(1.5f, 0.6f, 1.4f), red);
            P.Box(yawPivot, "Console", new Vector3(0.85f, 0.55f, -0.5f), new Vector3(0.25f, 0.5f, 0.45f), dark);
            P.Box(yawPivot, "ConsolePanel", new Vector3(0.98f, 0.7f, -0.5f), new Vector3(0.02f, 0.25f, 0.35f), P.Mat(P.Hex("2BD46A"), 0.9f, 0f, new Color(0.2f, 1.2f, 0.4f)));
            foreach (float x in new[] { -0.55f, 0.55f })
                P.Box(yawPivot, "Cheek", new Vector3(x, 0.6f, 0f), new Vector3(0.12f, 0.6f, 0.8f), red);
            elevPivot = P.Node(yawPivot, "BoomPivot", new Vector3(0f, BoomPivotY, 0f));
            P.Cyl(elevPivot, "Axle", Vector3.zero, 0.22f, 1.3f, Vector3.right, steel);
            liftRam = P.Node(yawPivot, "LiftRam", new Vector3(0f, 0.35f, 1.0f));
            P.Cyl(liftRam, "Ram", new Vector3(0f, 0f, 0.5f), 0.2f, 1f, Vector3.forward, steel);

            Transform baseSection = Section(elevPivot, "Section1", 1.05f, 0f, ladderMat, red);
            midSection = Section(baseSection, "Section2", 0.9f, 0.13f, ladderMat, null);
            flySection = Section(midSection, "Section3", 0.76f, 0.13f, ladderMat, null);
            baseSection.localPosition = new Vector3(0f, 0f, -SectionHeel);

            // ── 바스켓 (수평 유지, 붐과 별도 계층) ──
            basket = P.Node(root, "Basket", Vector3.zero);
            BuildBasket(steel, dark, yellow);
            firefighter = FirefighterFigure.Create(basket, FirefighterSpot, Quaternion.identity);
        }

        /// <summary>사다리 한 단: 좌우 난간(상·하 현), 발판, 세로 지주. 루트의 로컬 z 0~SectionLength</summary>
        private Transform Section(Transform parent, string name, float width, float yOffset, Material mat, Material accent)
        {
            Transform s = P.Node(parent, name, new Vector3(0f, yOffset, 0f));
            float L = SectionLength, hw = width * 0.5f;
            foreach (float x in new[] { -hw, hw })
            {
                P.Box(s, "TopChord", new Vector3(x, 0.32f, L * 0.5f), new Vector3(0.07f, 0.09f, L), mat);
                P.Box(s, "BottomChord", new Vector3(x, 0f, L * 0.5f), new Vector3(0.08f, 0.12f, L), mat);
                for (float z = 0.5f; z < L; z += 1.0f)
                    P.Box(s, "Strut", new Vector3(x, 0.16f, z), new Vector3(0.04f, 0.3f, 0.04f), mat);
                if (accent != null) P.Box(s, "Band", new Vector3(x * 1.02f, 0.05f, L * 0.5f), new Vector3(0.02f, 0.06f, L), accent);
            }
            for (float z = 0.3f; z < L; z += 0.35f)
                P.Cyl(s, "Rung", new Vector3(0f, 0.02f, z), 0.05f, width, Vector3.right, mat);
            return s;
        }

        private void BuildBasket(Material steel, Material dark, Material yellow)
        {
            const float hw = 0.9f, hd = 0.6f, rail = 1.05f;
            P.Box(basket, "Floor", new Vector3(0f, -0.04f, 0f), new Vector3(hw * 2f, 0.08f, hd * 2f), dark);
            P.Box(basket, "Underframe", new Vector3(0f, -0.2f, -0.3f), new Vector3(0.9f, 0.25f, 0.6f), steel);
            // 모서리 기둥
            foreach (float x in new[] { -hw, hw })
                foreach (float z in new[] { -hd, hd })
                    P.Box(basket, "Post", new Vector3(x, rail * 0.5f, z), new Vector3(0.06f, rail, 0.06f), steel);
            // 옆·뒤 난간 (상단·중간·발끝판)
            foreach (float x in new[] { -hw, hw })
                Rails(basket, new Vector3(x, 0f, 0f), new Vector3(0.05f, 0f, hd * 2f), rail, steel, yellow);
            Rails(basket, new Vector3(0f, 0f, -hd), new Vector3(hw * 2f, 0f, 0.05f), rail, steel, yellow);
            // 앞 난간: 양옆 고정 + 가운데 출입문 (경첩 x = -0.45)
            foreach (float x in new[] { -0.675f, 0.675f })
                Rails(basket, new Vector3(x, 0f, hd), new Vector3(0.45f, 0f, 0.05f), rail, steel, yellow);
            gateHinge = P.Node(basket, "GateHinge", new Vector3(-0.45f, 0f, hd));
            Rails(gateHinge, new Vector3(0.45f, 0f, 0f), new Vector3(0.9f, 0f, 0.05f), rail, steel, yellow);
            P.Box(basket, "ControlBox", new Vector3(hw - 0.15f, 0.85f, -hd + 0.12f), new Vector3(0.25f, 0.35f, 0.15f), dark);
            P.Box(basket, "Nozzle", new Vector3(-hw + 0.2f, rail + 0.05f, hd - 0.05f), new Vector3(0.12f, 0.12f, 0.35f), steel);
            // 작업등: 창문 안쪽을 비춘다
            P.Box(basket, "WorkLamp", new Vector3(0.6f, rail + 0.12f, hd - 0.05f), new Vector3(0.25f, 0.15f, 0.1f), P.Mat(Color.white, 0.9f, 0f, new Color(3f, 3f, 2.7f)));
            var lg = new GameObject("WorkLight");
            lg.transform.SetParent(basket, false);
            lg.transform.localPosition = new Vector3(0.6f, rail + 0.15f, hd + 0.05f);
            lg.transform.localRotation = Quaternion.Euler(12f, 0f, 0f);
            basketLight = lg.AddComponent<Light>();
            basketLight.type = LightType.Spot;
            basketLight.range = 14f; basketLight.spotAngle = 70f; basketLight.intensity = 9f;
            basketLight.color = new Color(1f, 0.97f, 0.9f);
            basketLight.shadows = LightShadows.Soft;
        }

        private static void Rails(Transform parent, Vector3 center, Vector3 span, float rail, Material steel, Material kick)
        {
            Vector3 len = new Vector3(Mathf.Max(span.x, 0.04f), 0.05f, Mathf.Max(span.z, 0.04f));
            P.Box(parent, "TopRail", center + new Vector3(0f, rail, 0f), len, steel);
            P.Box(parent, "MidRail", center + new Vector3(0f, rail * 0.5f, 0f), len, steel);
            P.Box(parent, "Kick", center + new Vector3(0f, 0.09f, 0f), new Vector3(len.x, 0.16f, len.z), kick);
        }

        private static Light PointLight(Transform parent, Vector3 pos, Color c)
        {
            var g = new GameObject("BarLight");
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            Light l = g.AddComponent<Light>();
            l.type = LightType.Point; l.range = 16f; l.intensity = 5f; l.color = c; l.shadows = LightShadows.None;
            return l;
        }

        /// <summary>차량·내린 바스켓이 차지할 자리의 조경/소품(나무·벤치·주차 차량 등)을 숨긴다 (보이는 것만, 큰 지면/건물은 제외)</summary>
        private void ClearParkingArea(float groundY)
        {
            var areas = new List<Bounds>();
            Vector3 c = transform.TransformPoint(0f, 2f, 0.5f);
            var b = new Bounds(c, Vector3.zero);
            foreach (Vector3 corner in new[] { new Vector3(-3.4f, 0f, -16f), new Vector3(3.4f, 6f, 7.5f) }) b.Encapsulate(transform.TransformPoint(corner));
            areas.Add(b);
            // 도로에서 들어오는 길 (차량 뒤쪽으로 40m)
            Vector3 back = -heading * 40f;
            var road = new Bounds(transform.position + back * 0.5f + Vector3.up * 2f, Vector3.zero);
            road.Encapsulate(transform.TransformPoint(-1.6f, 0f, 0f)); road.Encapsulate(transform.TransformPoint(1.6f, 5f, 0f));
            road.Encapsulate(transform.TransformPoint(-1.6f, 0f, -40f)); road.Encapsulate(transform.TransformPoint(1.6f, 5f, -40f));
            areas.Add(road);

            GameObject outdoor = GameObject.Find("OutdoorWorld");
            if (outdoor == null) return;
            int hidden = 0;
            foreach (Renderer r in outdoor.GetComponentsInChildren<Renderer>())
            {
                Bounds rb = r.bounds;
                if (rb.size.x > 18f || rb.size.z > 18f || rb.min.y > groundY + 9f || rb.max.y < groundY + 0.15f) continue;
                foreach (Bounds a in areas)
                    if (a.Intersects(rb)) { r.enabled = false; hidden++; break; }
            }
            if (hidden > 0) Debug.Log($"[LadderTruck] cleared {hidden} outdoor props around the parking spot");
        }

        // ═════════════════════ 자세 계산 ═════════════════════
        private void SolveDeploy(Vector3 basketFloorTarget, Vector3 towardBuilding)
        {
            Quaternion bRot = Quaternion.LookRotation(towardBuilding, Vector3.up);
            Vector3 tip = basketFloorTarget + bRot * TipOnBasket;
            Vector3 pivot = transform.TransformPoint(0f, TurntableTopY + BoomPivotY, TurntableZ);
            Vector3 d = tip - pivot;
            Vector3 flat = new Vector3(d.x, 0f, d.z);
            Vector3 localFlat = transform.InverseTransformDirection(flat);
            deployYaw = Mathf.Atan2(localFlat.x, localFlat.z) * Mathf.Rad2Deg;
            // 붐 끝은 붐 축보다 TipRise 만큼 위(겹친 단 두께)에 있다: 축 방향 길이 D 와 각도를 그만큼 보정
            float D = Mathf.Sqrt(Mathf.Max(0.01f, d.sqrMagnitude - TipRise * TipRise));
            deployElev = (Mathf.Atan2(d.y, flat.magnitude) - Mathf.Atan2(TipRise, D)) * Mathf.Rad2Deg;
            float need = D - RetractedReach;
            deployExt = Mathf.Clamp(need * 0.5f, 0f, MaxExtension);
            if (need * 0.5f > MaxExtension) Debug.LogWarning($"[LadderTruck] ladder too short: need {d.magnitude:0.0}m");
        }

        private static float RetractedReach => -SectionHeel + 2f * SectionSlideBase + SectionLength;
        private const float TipRise = 0.13f * 2f + 0.05f;   // 3단(fly) 높이 + 끝점 오프셋

        private void LateUpdate()
        {
            flashT += Time.deltaTime;
            bool redPhase = Mathf.Repeat(flashT, 0.5f) < 0.25f;
            if (barRed != null) barRed.enabled = redPhase;
            if (barBlue != null) barBlue.enabled = !redPhase;
            if (barRedR != null) barRedR.sharedMaterial = redPhase ? redOn : redOff;
            if (barBlueR != null) barBlueR.sharedMaterial = redPhase ? blueOff : blueOn;
            ApplyPose();
        }

        private void ApplyPose()
        {
            if (yawPivot == null) return;
            Vector3 prev = transform.position;
            transform.position = parkPos - heading * driveOffset + Vector3.up * (driveOffset > 0.05f ? Mathf.Sin(flashT * 9f) * 0.012f : 0f);
            float moved = Vector3.Dot(transform.position - prev, heading);
            wheelAngle += moved / 0.55f * Mathf.Rad2Deg;
            foreach (Transform w in wheels) w.localRotation = Quaternion.Euler(wheelAngle, 0f, 0f);

            for (int i = 0; i < outriggerBeams.Count; i++)
            {
                float s = Mathf.Sign(outriggerBeams[i].localPosition.x);
                float outK = Mathf.Clamp01(outrigger * 1.6f), downK = Mathf.Clamp01(outrigger * 1.6f - 0.6f);
                outriggerBeams[i].localPosition = new Vector3(s * (0.4f + 1.0f * outK), 1.0f, outriggerBeams[i].localPosition.z);
                outriggerJacks[i].localPosition = new Vector3(s * 1.25f, -0.38f * downK, 0f);
            }

            yawPivot.localRotation = Quaternion.Euler(0f, yaw, 0f);
            elevPivot.localRotation = Quaternion.Euler(-elev, 0f, 0f);
            midSection.localPosition = new Vector3(0f, 0.13f, SectionSlideBase + ext);
            flySection.localPosition = new Vector3(0f, 0.13f, SectionSlideBase + ext);

            // 유압 기립 실린더: 회전대 앞쪽 → 붐 하부 2.6m 지점
            Vector3 ramTo = elevPivot.TransformPoint(0f, -0.1f, 2.6f);
            Vector3 ramDir = ramTo - liftRam.position;
            if (ramDir.sqrMagnitude > 0.01f)
            {
                liftRam.rotation = Quaternion.LookRotation(ramDir, yawPivot.up);
                liftRam.localScale = new Vector3(1f, 1f, ramDir.magnitude);
            }

            // 바스켓: 붐 끝에 매달려 늘 수평, 붐이 향하는 수평 방향을 본다
            Vector3 tip = flySection.TransformPoint(0f, 0.05f, SectionLength);
            Vector3 fwd = elevPivot.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = transform.forward;
            Quaternion bRot = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            basket.SetPositionAndRotation(tip - bRot * TipOnBasket, bRot);
            if (gateHinge != null) gateHinge.localRotation = Quaternion.Euler(0f, 95f * gateOpen, 0f);

            if (Rider != null) Rider.position = basket.TransformPoint(RiderLocal);
        }

        // ═════════════════════ 연출 ═════════════════════
        /// <summary>단지 도로에서 들어와 정차 (감속)</summary>
        public IEnumerator DriveIn(float seconds)
        {
            const float startDist = 38f;
            float dur = Mathf.Max(0.5f, seconds);
            for (float t = 0f; t < 1f; t += Time.deltaTime / dur)
            {
                float k = 1f - (1f - t) * (1f - t);   // ease-out
                driveOffset = startDist * (1f - k);
                yield return null;
            }
            driveOffset = 0f;
        }

        /// <summary>아웃트리거 → 선회 → 기립 → 신장. 끝나면 바스켓이 창문 앞에 붙고 출입문이 열린다</summary>
        public IEnumerator Deploy(float seconds)
        {
            float dur = Mathf.Max(1f, seconds);
            firefighter.SetPose(FirefighterFigure.Pose.Idle);
            for (float t = 0f; t < 1f; t += Time.deltaTime / dur)
            {
                SetDeployProgress(t);
                yield return null;
            }
            SetDeployProgress(1f);
            Deployed = true;
        }

        private void SetDeployProgress(float t)
        {
            // 먼저 세우고(건물 1층에 부딪히지 않게) → 창문 쪽으로 선회 → 마지막에 늘려 창문에 붙인다
            outrigger = Phase(t, 0f, 0.18f);
            float ek = Phase(t, 0.15f, 0.5f), yk = Phase(t, 0.42f, 0.68f), xk = Phase(t, 0.64f, 0.97f);
            yaw = Mathf.LerpAngle(RestYaw, deployYaw, yk);
            elev = Mathf.Lerp(RestElev, deployElev, ek);
            ext = Mathf.Lerp(0f, deployExt, xk);
            gateOpen = Phase(t, 0.97f, 1f);
        }

        /// <summary>
        /// 하강 자세 (0 = 창문 앞 전개 상태, 1 = 지상). 바스켓이 건물 벽을 뚫지 않도록 순서를 지킨다:
        ///   ① 각도·방향은 그대로 두고 사다리를 접는다 (끝이 붐 선을 따라 벽에서 멀어지며 내려온다)
        ///   ② 높이 세운 채 건물 반대쪽(차량 뒤)으로 선회한다 (짧아진 붐이라 바스켓은 회전대 가까이에서 돈다)
        ///   ③ 건물에서 멀어진 쪽에서 각도를 낮춰 지상으로 내려온다
        /// 예전에는 다 펴진 붐을 건물 쪽으로 향한 채 각도부터 낮춰서, 바스켓이 벽 안으로 들어갔다.
        /// </summary>
        public void SetLowerProgress(float t)
        {
            driveOffset = 0f; outrigger = 1f;
            ext = Mathf.Lerp(deployExt, 0f, Phase(t, 0f, 0.4f));
            yaw = Mathf.LerpAngle(deployYaw, LowerYaw, Phase(t, 0.36f, 0.64f));
            elev = Mathf.Lerp(deployElev, LowerElev, Phase(t, 0.6f, 1f));
            gateOpen = 0f;
            ApplyPose();
        }

        /// <summary>전개 진행도(0~1) 자세를 바로 적용 (테스트용)</summary>
        public void ApplyDeployProgress(float t) { driveOffset = 0f; SetDeployProgress(t); ApplyPose(); }

        /// <summary>바스켓이 차지하는 상자 (충돌 검사용, 난간 높이 포함)</summary>
        public void BasketBox(out Vector3 center, out Vector3 halfExtents, out Quaternion rotation)
        {
            rotation = basket.rotation;
            center = basket.TransformPoint(0f, 0.55f, 0f);
            halfExtents = new Vector3(0.9f, 0.55f, 0.6f);
        }

        /// <summary>붐 피벗과 끝 (충돌 검사용)</summary>
        public void BoomLine(out Vector3 from, out Vector3 to)
        {
            from = elevPivot.position;
            to = flySection.TransformPoint(0f, 0.05f, SectionLength);
        }

        /// <summary>테스트용: 즉시 정차 + 전개 완료 자세</summary>
        public void SnapDeployed()
        {
            driveOffset = 0f;
            SetDeployProgress(1f);
            Deployed = true;
            ApplyPose();
        }

        private static float Phase(float t, float a, float b) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

        private static readonly Vector3 FirefighterSpot = new Vector3(0.42f, 0f, 0.12f);   // 바스켓 안 구조대원 자리 (로컬)
        private static readonly Vector3 RiderSpot = new Vector3(-0.4f, 0.02f, 0.05f);      // 바스켓 안 플레이어 자리 (로컬)

        /// <summary>
        /// 대피공간 창문 밖은 폭 약 3.4m 의 콘크리트 턱(10층 슬래브)이고, 아래층 외벽선은 그 끝이다. 사다리가 아래층 외벽을 뚫지 않도록
        /// 바스켓은 외벽선 바로 밖에 붙고, 구조대원이 출입문으로 내려 턱을 걸어 창문 앞까지 온다. 도착하면 창문 안으로 손을 내민다.
        /// windowOutside: 창문 바로 바깥, 턱 위 발 위치 (월드)
        /// </summary>
        public IEnumerator ApproachWindow(Vector3 windowOutside)
        {
            Transform ff = firefighter.transform;
            ff.SetParent(null, true);
            firefighter.SetPose(FirefighterFigure.Pose.Idle);
            EventBus.ShowSubtitle("구조대원: 119 구조대입니다! 지금 그쪽으로 가겠습니다!", 3f);
            Vector3[] path = { ff.position, basket.TransformPoint(0.3f, 0f, 0.95f), windowOutside };
            yield return Walk(ff, path, 1.5f, basket.forward);
            firefighter.SetPose(FirefighterFigure.Pose.Reach);
            firefighter.SetReachHeight(0.8f);
        }

        /// <summary>구조대원을 경로를 따라 걷게 한다 (발걸음 높낮이, 진행 방향을 본다)</summary>
        private IEnumerator Walk(Transform who, Vector3[] path, float speed, Vector3 faceAtEnd)
        {
            float len = PathLength(path), dur = Mathf.Max(0.3f, len / speed);
            for (float t = 0f; t < 1f; t += Time.deltaTime / dur)
            {
                PlaceWalker(who, path, len, Mathf.SmoothStep(0f, 1f, t), faceAtEnd);
                yield return null;
            }
            PlaceWalker(who, path, len, 1f, faceAtEnd);
        }

        private static void PlaceWalker(Transform who, Vector3[] path, float len, float k, Vector3 faceAtEnd)
        {
            Vector3 p = Along(path, k), ahead = Along(path, Mathf.Min(1f, k + 0.04f));
            Vector3 dir = ahead - p; dir.y = 0f;
            p.y += k < 1f ? Mathf.Abs(Mathf.Sin(k * len * Mathf.PI / 0.7f)) * 0.03f : 0f;
            who.position = p;
            Vector3 f = k >= 0.97f || dir.sqrMagnitude < 1e-5f ? faceAtEnd : dir.normalized;
            f.y = 0f;
            if (f.sqrMagnitude > 1e-5f) who.rotation = Quaternion.Slerp(who.rotation, Quaternion.LookRotation(f.normalized, Vector3.up), 1f - Mathf.Exp(-10f * Time.deltaTime));
        }

        private static float PathLength(Vector3[] p) { float l = 0f; for (int i = 1; i < p.Length; i++) l += Vector3.Distance(p[i - 1], p[i]); return Mathf.Max(0.001f, l); }

        private static Vector3 Along(Vector3[] p, float k)
        {
            float target = Mathf.Clamp01(k) * PathLength(p);
            for (int i = 1; i < p.Length; i++)
            {
                float seg = Vector3.Distance(p[i - 1], p[i]);
                if (target <= seg || i == p.Length - 1) return Vector3.Lerp(p[i - 1], p[i], seg > 0f ? Mathf.Clamp01(target / seg) : 1f);
                target -= seg;
            }
            return p[p.Length - 1];
        }

        /// <summary>
        /// 구조: 구조대원이 손을 잡아 창문 밖 턱으로 꺼내고 → 부축해 바스켓까지 걸어가 태운다 → 산소마스크 → 안전고리 → 붐을 접어 지상으로 → 암전.
        /// 플레이어 조작은 연출 동안 멈춘다 (CharacterController 를 꺼서 창틀·추락 구역에 걸리지 않는다).
        /// windowSill: 창틀 위 발 위치 (열린 틈 중앙). 창 밖 턱 높이는 10층 바닥(y 0)
        /// </summary>
        public IEnumerator RescuePlayer(PlayerController player, Vector3 windowSill)
        {
            if (player == null) yield break;
            PlayerVitals vitals = player.GetComponent<PlayerVitals>();
            if (vitals == null) vitals = FindFirstObjectByType<PlayerVitals>();
            var cc = player.GetComponent<CharacterController>();
            player.ControlSuspended = true;
            if (cc != null) cc.enabled = false;
            Transform cam = player.CameraRoot;
            Vector3 camLocal0 = cam != null ? cam.localPosition : new Vector3(0f, 1.5f, 0f);
            float eye = Mathf.Max(1.2f, camLocal0.y);
            var look = new Looker(player, cam);
            Transform ff = firefighter.transform;
            Vector3 toOut = -basket.forward;                              // 창문 → 바스켓 방향 (건물 밖)
            Vector3 side = Vector3.Cross(Vector3.up, toOut).normalized;   // 턱 위에서 옆으로 비켜서는 방향
            const float ledgeY = 0f;

            // 1) 손을 잡는다
            EventBus.ShowSubtitle("구조대원: 제 손 잡으세요! 꽉 잡으셨죠? 천천히 넘어오세요.", 3f);
            firefighter.SetPose(FirefighterFigure.Pose.Reach);
            firefighter.SetReachHeight(1f);
            yield return look.Run(0.7f, () => firefighter.RightHand, null);
            player.Shake(0.03f, 0.4f);

            // 2) 창틀을 넘어 턱 위로 (몸을 낮춰 열린 틈을 통과). 구조대원은 손을 잡은 채 물러나 옆으로 비켜선다
            Vector3 p0 = player.transform.position;
            Vector3 sill = windowSill;
            Vector3 approach = sill - toOut * 0.35f; approach.y = p0.y;
            Vector3 ledge = sill + toOut * 0.65f; ledge.y = ledgeY;
            Vector3 ff0 = ff.position, ffAside = ledge + toOut * 0.35f + side * 0.6f; ffAside.y = ledgeY;
            float climb = 2.6f;
            for (float t = 0f; t < 1f; t += Time.deltaTime / climb)
            {
                float k = Mathf.SmoothStep(0f, 1f, t);
                Vector3 pos;
                if (k < 0.3f) pos = Vector3.Lerp(p0, approach, k / 0.3f);
                else if (k < 0.65f) { float u = (k - 0.3f) / 0.35f; pos = Vector3.Lerp(approach, sill, u); pos.y = Mathf.Lerp(approach.y, sill.y, Mathf.Sin(u * Mathf.PI * 0.5f)); }
                else { float u = (k - 0.65f) / 0.35f; pos = Vector3.Lerp(sill, ledge, u); pos.y = Mathf.Lerp(sill.y, ledge.y, u * u); }
                player.transform.position = pos;
                // 창문을 지날 때는 웅크린 눈높이 (창 높이 1m)
                float duck = k < 0.2f ? Mathf.Lerp(eye, 0.55f, k / 0.2f) : k > 0.85f ? Mathf.Lerp(0.55f, eye, (k - 0.85f) / 0.15f) : 0.55f;
                if (cam != null) cam.localPosition = new Vector3(0f, duck, 0f);
                ff.position = Vector3.Lerp(ff0, ffAside, Phase(k, 0.25f, 0.8f));
                Vector3 fl = player.transform.position - ff.position; fl.y = 0f;
                if (fl.sqrMagnitude > 0.01f) ff.rotation = Quaternion.Slerp(ff.rotation, Quaternion.LookRotation(fl.normalized), 1f - Mathf.Exp(-8f * Time.deltaTime));
                look.Step(k < 0.65f ? firefighter.Head.position : basket.TransformPoint(0f, 0.9f, 0.4f), 6f);
                yield return null;
            }
            if (cam != null) cam.localPosition = new Vector3(0f, eye, 0f);
            EventBus.ShowMessage("구조대원이 몸을 붙잡아 창문 밖으로 꺼내 주었다.");

            // 3) 부축받아 턱 위를 걸어 바스켓에 탄다 (턱 끝 = 외벽선 바로 밖에 바스켓 출입문)
            firefighter.SetPose(FirefighterFigure.Pose.Hold);
            EventBus.ShowSubtitle("구조대원: 아래 보지 마시고, 저만 따라오세요. 거의 다 왔습니다.", 3f);
            Vector3[] pPath = { player.transform.position, basket.TransformPoint(-0.25f, 0f, 1.0f), basket.TransformPoint(RiderSpot) };
            Vector3[] fPath = { ff.position, basket.TransformPoint(0.35f, 0f, 1.05f), basket.TransformPoint(FirefighterSpot) };
            pPath[1].y = ledgeY; fPath[0].y = ledgeY; fPath[1].y = ledgeY;
            float pLen = PathLength(pPath), fLen = PathLength(fPath);
            float walk = Mathf.Max(2.2f, pLen / 1.1f);
            for (float t = 0f; t < 1f; t += Time.deltaTime / walk)
            {
                float k = Mathf.SmoothStep(0f, 1f, t);
                Vector3 pp = Along(pPath, k);
                pp.y += k < 1f ? Mathf.Abs(Mathf.Sin(k * pLen * Mathf.PI / 0.65f)) * 0.025f : 0f;
                player.transform.position = pp;
                PlaceWalker(ff, fPath, fLen, k, basket.forward);
                look.Step(k < 0.7f ? basket.TransformPoint(0f, 0.7f, -0.2f) : basket.TransformPoint(0f, 0.6f, -6f), 4f);
                yield return null;
            }
            ff.SetParent(basket, true);
            ff.localPosition = FirefighterSpot;
            ff.localRotation = Quaternion.identity;
            Rider = player.transform; RiderLocal = RiderSpot;
            gateOpen = 0f;
            EventBus.ShowMessage("바스켓에 올라탔다. 구조대원이 출입문을 닫았다.");

            // 3) 산소마스크
            Transform ff = firefighter.transform;
            Quaternion ffFront = ff.localRotation;
            ff.localRotation = Quaternion.Euler(0f, -90f, 0f);   // 플레이어 쪽으로 돌아선다
            firefighter.SetPose(FirefighterFigure.Pose.Mask);
            EventBus.ShowSubtitle("구조대원: 연기 많이 마셨죠? 이 마스크 쓰세요. 천천히, 깊게 숨 쉬세요.", 3.2f);
            yield return look.Run(3.2f, () => firefighter.Head.position, dt => { if (vitals != null) vitals.Modify(12f * dt); });

            // 4) 안전고리 → 하강 시작
            firefighter.SetPose(FirefighterFigure.Pose.Hold);
            ff.localRotation = ffFront;
            EventBus.ShowSubtitle("구조대원: 안전고리 걸었습니다. 이제 내려갑니다. 난간 꼭 잡으세요!", 2.6f);
            if (ScreenFlash.Instance != null) ScreenFlash.Instance.Flash(new Color(0.9f, 0.95f, 1f), 0.12f, 0.6f);
            yield return look.Run(1.4f, () => basket.TransformPoint(0f, 0.6f, -6f), dt => { if (vitals != null) vitals.Modify(6f * dt); });

            // 5) 붐을 접으며 지상으로
            float lowerDur = 10.5f;
            bool said = false;
            for (float t = 0f; t < 1f; t += Time.deltaTime / lowerDur)
            {
                SetLowerProgress(t);
                if (vitals != null) vitals.Modify(5f * Time.deltaTime);
                if (!said && t > 0.45f) { said = true; EventBus.ShowSubtitle("구조대원: 거의 다 왔습니다. 정말 잘 버티셨어요.", 3f); }
                // 처음엔 불타는 건물, 다음엔 아래 지상(구급차)을 본다
                Vector3 target = t < 0.4f ? basket.TransformPoint(0f, -1.5f, -5f) : basket.TransformPoint(0f, -3f, 6f);
                look.Step(target, 1.6f);
                yield return null;
            }
            EventBus.ShowSubtitle("지상에 도착했다. 구급대원들이 들것을 들고 달려온다.", 3f);
            yield return look.Run(1.6f, () => transform.TransformPoint(-2.5f, 1.2f, -14f), null);
            if (ScreenFlash.Instance != null) ScreenFlash.Instance.Flash(Color.black, 1f, 2.5f);
            yield return new WaitForSeconds(0.6f);
        }

        /// <summary>연출 중 카메라 시선 (플레이어 몸 yaw + 카메라 pitch)</summary>
        private class Looker
        {
            private readonly PlayerController player;
            private readonly Transform cam;
            private float yaw, pitch;

            public Looker(PlayerController p, Transform c)
            {
                player = p; cam = c;
                yaw = p.transform.eulerAngles.y;
                pitch = c != null ? NormalizeAngle(c.localEulerAngles.x) : 0f;
            }

            public void Step(Vector3 target, float speed)
            {
                Vector3 eye = cam != null ? cam.position : player.transform.position + Vector3.up * 1.5f;
                Vector3 d = target - eye;
                if (d.sqrMagnitude < 1e-4f) return;
                float ty = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                float tp = Mathf.Clamp(-Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, -70f, 75f);
                float k = 1f - Mathf.Exp(-speed * Time.deltaTime);
                yaw = Mathf.LerpAngle(yaw, ty, k);
                pitch = Mathf.Lerp(pitch, tp, k);
                player.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                if (cam != null) cam.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            public IEnumerator Run(float seconds, System.Func<Vector3> target, System.Action<float> each)
            {
                for (float t = 0f; t < seconds; t += Time.deltaTime)
                {
                    Step(target(), 5f);
                    each?.Invoke(Time.deltaTime);
                    yield return null;
                }
            }

            private static float NormalizeAngle(float a) => a > 180f ? a - 360f : a;
        }
    }
}
