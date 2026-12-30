using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// 싱글플레이 디버그 메뉴. F12로 켜고 끄며, 켜져 있는 동안에만 1~5로 원하는 화면으로 바로 넘어간다.
// 씬에 배치하지 않는다 — Available이 true면 GameManager.Start가 자기 오브젝트에 붙인다.
// 화면 전환은 전부 GameManager의 Debug* 함수에 맡기고, 여기서는 입력과 안내 표시만 담당한다.
public class DebugMenu : MonoBehaviour
{
    // 디버그 메뉴 사용 가능 여부. false로 바꾸면 F12를 포함해 아무것도 동작하지 않는다.
    public static readonly bool Available = true;

    private const string MapName = "Debug";
    private const string ToggleAction = "Toggle";

    private (string key, string label, Action run)[] _items;
    private InputActionMap _map;
    private bool _isOpen;

    private void Awake()
    {
        GameManager game = GameManager.Instance;
        _items = new (string, string, Action)[]
        {
            ("1", "적 선택", game.DebugSelectEnemy),
            ("2", "전투 시작 (마지막으로 고른 적)", game.DebugStartBattle),
            ("3", "보상 선택", game.DebugShowReward),
            ("4", "승리 화면", game.DebugGameWin),
            ("5", "패배 화면", game.DebugGameOver),
        };

        // 에셋(PlayerAction)을 건드리지 않도록 전용 map을 코드로 만든다.
        _map = new InputActionMap(MapName);
        _map.AddAction(ToggleAction, InputActionType.Button, "<Keyboard>/f12");
        foreach (var item in _items)
            _map.AddAction(item.key, InputActionType.Button, $"<Keyboard>/{item.key}");
    }

    // 화면별 입력 stack과 무관하게 항상 받아야 하므로 overlay로 등록한다.
    private void OnEnable()
    {
        var bindings = new Dictionary<string, Action> { [ToggleAction] = () => _isOpen = !_isOpen };
        foreach (var item in _items)
            bindings[item.key] = () =>
            {
                if (_isOpen) item.run();
            };
        PlayerInputManager.Instance?.LoadOverlay(_map, bindings);
    }

    private void OnDisable()
    {
        PlayerInputManager.Instance?.UnloadOverlay(MapName);
        _map.Disable();
    }

    private void OnDestroy() => _map?.Dispose();

    private void OnGUI()
    {
        if (!_isOpen) return;

        GUILayout.BeginArea(new Rect(10, 10, 280, 170), GUI.skin.box);
        GUILayout.Label("DEBUG (F12: 닫기)");
        foreach (var item in _items)
            GUILayout.Label($"{item.key}: {item.label}");
        GUILayout.EndArea();
    }
}
