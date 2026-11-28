using System.Collections.Generic;
using UnityEngine;

namespace GameGameplay
{
    /// <summary>
    /// 고가사다리차·소방관 런타임 모델용 프리미티브/머티리얼 헬퍼.
    /// 메시는 Unity 내장 프리미티브(Cube/Cylinder/Sphere)만 쓰고 콜라이더는 즉시 지운다 (런타임 생성 메시는 프리팹/씬에 남지 않으므로 쓰지 않는다).
    /// 머티리얼은 씬과 같은 URP Lit 셰이더로 색마다 한 번만 만든다.
    /// </summary>
    public static class RescuePrims
    {
        private static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
        private static Shader lit;

        public static Material Mat(Color c, float smooth = 0.35f, float metal = 0f, Color? emission = null)
        {
            string key = $"{c}|{smooth}|{metal}|{emission}";
            if (cache.TryGetValue(key, out Material m) && m != null) return m;
            if (lit == null) lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Standard");
            m = new Material(lit) { name = "Rescue_" + ColorUtility.ToHtmlStringRGB(c) };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value);
            }
            cache[key] = m;
            return m;
        }

        public static Color Hex(string hex) => ColorUtility.TryParseHtmlString("#" + hex, out Color c) ? c : Color.magenta;

        public static Transform Node(Transform parent, string name, Vector3 localPos, Quaternion? localRot = null)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = localPos;
            t.localRotation = localRot ?? Quaternion.identity;
            return t;
        }

        public static GameObject Box(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat, Quaternion? rot = null)
            => Prim(PrimitiveType.Cube, parent, name, localPos, size, mat, rot);

        /// <summary>원기둥: axis 방향(로컬)으로 길이 length, 지름 diameter</summary>
        public static GameObject Cyl(Transform parent, string name, Vector3 localPos, float diameter, float length, Vector3 axis, Material mat)
        {
            Quaternion rot = Quaternion.FromToRotation(Vector3.up, axis.normalized);
            return Prim(PrimitiveType.Cylinder, parent, name, localPos, new Vector3(diameter, length * 0.5f, diameter), mat, rot);
        }

        public static GameObject Ball(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat)
            => Prim(PrimitiveType.Sphere, parent, name, localPos, size, mat, null);

        private static GameObject Prim(PrimitiveType type, Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat, Quaternion? rot)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            g.name = name;
            Collider col = g.GetComponent<Collider>();
            if (col != null) { col.enabled = false; Object.Destroy(col); }
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localRotation = rot ?? Quaternion.identity;
            g.transform.localScale = scale;
            Renderer r = g.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            return g;
        }

        /// <summary>3D 글자 (차체 "119" 표기 등). 내장 폰트라 숫자/영문만</summary>
        public static void Label(Transform parent, string text, Vector3 localPos, Quaternion localRot, float size, Color color)
        {
            var go = new GameObject("Label_" + text);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            var tm = go.AddComponent<TextMesh>();
            Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) { Object.Destroy(go); return; }
            tm.font = f;
            tm.text = text;
            tm.fontSize = 64;
            tm.characterSize = size / 10f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            tm.color = color;
            go.GetComponent<MeshRenderer>().sharedMaterial = f.material;
        }
    }
}
