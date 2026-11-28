using System;
using System.Reflection;
using GameCore;
using UnityEngine;

namespace GameGameplay
{
    /// <summary>
    /// 사다리차 바스켓이 대피공간 창문에 붙은 뒤 창문 앞에 나타나는 "(E) 구조대원의 손 잡기" 상호작용.
    /// 씬 재빌드 없이 쓰도록 Act 4 가 런타임에 만든다 (Spawn). 누르면 콜백(구조 엔딩)을 실행하고 사라진다.
    /// </summary>
    public class LadderExitInteractable : InteractableObject
    {
        public const string ExitId = "ladder_exit";
        private Action onExit;
        private string prompt = "사다리로 탈출";

        public static LadderExitInteractable Spawn(Vector3 position, Action onExit, string prompt = null)
        {
            var go = new GameObject(ExitId);
            go.transform.position = position;
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(0.12f, 1.3f, 0.9f);   // 창문 안쪽 면에 붙는 얇은 판 (조준용)
            var x = go.AddComponent<LadderExitInteractable>();
            x.onExit = onExit;
            if (!string.IsNullOrEmpty(prompt)) x.prompt = prompt;
            typeof(InteractableObject).GetField("id", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(x, ExitId);
            return x;
        }

        public override string GetPrompt() => prompt;
        public override float HoldSeconds => 0f;

        protected override void OnInteract(PlayerInteractor interactor)
        {
            Interactable = false;
            Publish(ScenarioEventType.Interacted);
            onExit?.Invoke();
        }
    }
}
