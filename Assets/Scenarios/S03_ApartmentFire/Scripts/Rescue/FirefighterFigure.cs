using UnityEngine;
using P = GameGameplay.RescuePrims;

namespace GameGameplay
{
    /// <summary>
    /// 고가사다리차 바스켓에 타고 올라오는 구조대원 (프리미티브 인형, 런타임 생성).
    /// 방화복(남색 + 노란 반사띠), 헬멧, 공기호흡기 용기, 헤드랜턴. 로컬 +z 가 정면, 원점이 발바닥.
    /// 팔은 어깨 피벗을 돌려 동작한다: Reach(손 내밀기), Wave(손 흔들기), Hold(옆 사람 어깨 잡기), Mask(마스크 건네기).
    /// </summary>
    public class FirefighterFigure : MonoBehaviour
    {
        public enum Pose { Idle, Wave, Reach, Hold, Mask }

        private Transform body, head, rightShoulder, leftShoulder;
        private Pose pose = Pose.Idle;
        private float t, reachTarget = 0.9f;
        private Light headLamp;

        public Pose CurrentPose => pose;
        public Transform Head => head;
        /// <summary>오른손 끝 위치 (월드)</summary>
        public Vector3 RightHand => rightShoulder != null ? rightShoulder.TransformPoint(0f, -0.66f, 0f) : transform.position;

        public static FirefighterFigure Create(Transform parent, Vector3 localPos, Quaternion localRot)
        {
            var go = new GameObject("Firefighter");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            var f = go.AddComponent<FirefighterFigure>();
            f.Build();
            return f;
        }

        private void Build()
        {
            Material coat = P.Mat(P.Hex("1F2A44"), 0.25f);
            Material pants = P.Mat(P.Hex("1B2438"), 0.2f);
            Material stripe = P.Mat(P.Hex("E8E04A"), 0.6f, 0f, new Color(0.35f, 0.33f, 0.08f));
            Material silver = P.Mat(P.Hex("C9CED6"), 0.8f, 0.7f);
            Material boot = P.Mat(P.Hex("111111"), 0.3f);
            Material glove = P.Mat(P.Hex("3A2E22"), 0.2f);
            Material helmet = P.Mat(P.Hex("F2C230"), 0.7f);
            Material skin = P.Mat(P.Hex("D9A983"), 0.3f);
            Material visor = P.Mat(P.Hex("20262E"), 0.9f, 0.3f);
            Material tank = P.Mat(P.Hex("B8BEC6"), 0.75f, 0.8f);

            body = P.Node(transform, "Body", Vector3.zero);
            // 다리 · 장화
            foreach (float x in new[] { -0.11f, 0.11f })
            {
                P.Box(body, "Boot", new Vector3(x, 0.13f, 0.03f), new Vector3(0.15f, 0.26f, 0.29f), boot);
                P.Box(body, "Leg", new Vector3(x, 0.6f, 0f), new Vector3(0.17f, 0.7f, 0.2f), pants);
                P.Box(body, "LegStripe", new Vector3(x, 0.38f, 0f), new Vector3(0.18f, 0.06f, 0.21f), stripe);
            }
            // 몸통 (방화복 상의)
            P.Box(body, "Coat", new Vector3(0f, 1.2f, 0f), new Vector3(0.48f, 0.66f, 0.3f), coat);
            P.Box(body, "CoatHem", new Vector3(0f, 0.9f, 0f), new Vector3(0.5f, 0.1f, 0.32f), coat);
            P.Box(body, "ChestStripe", new Vector3(0f, 1.3f, 0f), new Vector3(0.49f, 0.06f, 0.31f), stripe);
            P.Box(body, "WaistStripe", new Vector3(0f, 0.98f, 0f), new Vector3(0.51f, 0.06f, 0.33f), stripe);
            P.Box(body, "Harness", new Vector3(0f, 1.15f, 0.155f), new Vector3(0.06f, 0.6f, 0.02f), boot);
            P.Label(body, "119", new Vector3(0f, 1.18f, -0.235f), Quaternion.Euler(0f, 180f, 0f), 0.11f, P.Hex("E8E04A"));
            // 공기호흡기 용기 (등)
            P.Cyl(body, "AirTank", new Vector3(0f, 1.18f, -0.23f), 0.18f, 0.58f, Vector3.up, tank);
            P.Box(body, "TankStrap", new Vector3(0f, 1.18f, -0.16f), new Vector3(0.4f, 0.05f, 0.04f), boot);

            // 머리 · 헬멧 · 면체
            head = P.Node(body, "Head", new Vector3(0f, 1.66f, 0.01f));
            P.Ball(head, "Face", Vector3.zero, new Vector3(0.21f, 0.24f, 0.22f), skin);
            P.Box(head, "Mask", new Vector3(0f, -0.03f, 0.1f), new Vector3(0.17f, 0.14f, 0.06f), visor);
            P.Cyl(head, "Regulator", new Vector3(0f, -0.08f, 0.14f), 0.07f, 0.05f, Vector3.forward, boot);
            P.Ball(head, "Helmet", new Vector3(0f, 0.08f, -0.01f), new Vector3(0.3f, 0.22f, 0.32f), helmet);
            P.Cyl(head, "Brim", new Vector3(0f, 0.03f, -0.02f), 0.36f, 0.025f, Vector3.up, helmet);
            P.Box(head, "HelmetStripe", new Vector3(0f, 0.12f, 0f), new Vector3(0.305f, 0.03f, 0.2f), silver);
            P.Box(head, "Lamp", new Vector3(0.07f, 0.08f, 0.15f), new Vector3(0.06f, 0.04f, 0.05f), P.Mat(Color.white, 0.9f, 0f, new Color(2f, 2f, 1.8f)));
            var lampGo = new GameObject("HeadLamp");
            lampGo.transform.SetParent(head, false);
            lampGo.transform.localPosition = new Vector3(0.07f, 0.08f, 0.18f);
            lampGo.transform.localRotation = Quaternion.Euler(8f, 0f, 0f);
            headLamp = lampGo.AddComponent<Light>();
            headLamp.type = LightType.Spot;
            headLamp.range = 9f;
            headLamp.spotAngle = 48f;
            headLamp.intensity = 6f;
            headLamp.color = new Color(1f, 0.96f, 0.88f);
            headLamp.shadows = LightShadows.None;

            // 팔 (어깨 피벗)
            rightShoulder = Arm("RightArm", 0.31f, coat, stripe, glove);
            leftShoulder = Arm("LeftArm", -0.31f, coat, stripe, glove);
        }

        private Transform Arm(string name, float x, Material coat, Material stripe, Material glove)
        {
            Transform s = P.Node(body, name, new Vector3(x, 1.47f, 0f));
            P.Box(s, "Upper", new Vector3(0f, -0.3f, 0f), new Vector3(0.14f, 0.62f, 0.15f), coat);
            P.Box(s, "Stripe", new Vector3(0f, -0.42f, 0f), new Vector3(0.15f, 0.05f, 0.16f), stripe);
            P.Box(s, "Glove", new Vector3(0f, -0.66f, 0.01f), new Vector3(0.12f, 0.13f, 0.13f), glove);
            return s;
        }

        public void SetPose(Pose p) { pose = p; }
        /// <summary>손 내밀기 높이 (0 = 수평보다 아래, 1 = 수평)</summary>
        public void SetReachHeight(float k) { reachTarget = Mathf.Clamp01(k); }
        public void SetLamp(bool on) { if (headLamp != null) headLamp.enabled = on; }

        private void Update()
        {
            if (rightShoulder == null) return;
            float dt = Time.deltaTime;
            t += dt;
            // 숨쉬기
            if (body != null) body.localPosition = new Vector3(0f, Mathf.Sin(t * 2.2f) * 0.006f, 0f);

            Quaternion r, l;
            switch (pose)
            {
                case Pose.Wave:
                    r = Quaternion.Euler(0f, 0f, 150f + Mathf.Sin(t * 7f) * 22f);
                    l = Quaternion.Euler(-10f, 0f, -8f);
                    break;
                case Pose.Reach:
                    r = Quaternion.Euler(-(60f + 30f * reachTarget) + Mathf.Sin(t * 3f) * 4f, 0f, 6f);
                    l = Quaternion.Euler(-35f, 0f, -12f);   // 다른 손은 바스켓 난간을 잡는다
                    break;
                case Pose.Hold:
                    r = Quaternion.Euler(-35f, 0f, 10f);    // 오른손은 난간
                    l = Quaternion.Euler(-45f, 0f, -60f);   // 왼쪽에 선 사람(플레이어)의 어깨를 감싼다
                    break;
                case Pose.Mask:
                    r = Quaternion.Euler(-95f, 0f, -25f);
                    l = Quaternion.Euler(-60f, 0f, 20f);
                    break;
                default:
                    r = Quaternion.Euler(-35f, 0f, 10f);
                    l = Quaternion.Euler(-35f, 0f, -10f);
                    break;
            }
            float k = 1f - Mathf.Exp(-8f * dt);
            rightShoulder.localRotation = Quaternion.Slerp(rightShoulder.localRotation, r, k);
            leftShoulder.localRotation = Quaternion.Slerp(leftShoulder.localRotation, l, k);
        }
    }
}
