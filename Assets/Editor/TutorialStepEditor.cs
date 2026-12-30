using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditor.SceneManagement;
using UnityEngine;

// Tools > Tutorial > Step Editor. 튜토리얼을 실행한 채로 단계별 하이라이트/설명창을 Scene 뷰에서 끌어
// 맞춘다. 값은 TutorialSequence 에셋에 바로 기록되므로 플레이를 꺼도 남는다.
public class TutorialStepEditor : EditorWindow
{
    private const string BattleScenePath = "Assets/Scenes/SinglePlayMode.unity";
    private const string StartSceneOverriddenKey = "Tutorial.StartSceneOverridden";

    private readonly BoxBoundsHandle _highlightHandle = new BoxBoundsHandle();
    private readonly BoxBoundsHandle _messageHandle = new BoxBoundsHandle();
    private SerializedObject _serialized;
    private int _selected;
    private Vector2 _scroll;

    [MenuItem("Tools/Tutorial/Step Editor")]
    private static void Open() => GetWindow<TutorialStepEditor>("Tutorial Steps");

    [MenuItem("Tools/Tutorial/Play Tutorial")]
    private static void PlayTutorial()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        // 열려 있는 씬과 상관없이 전투 씬에서 시작시킨다. 플레이가 끝나면 OnPlayModeChanged가 되돌린다.
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(BattleScenePath);
        SessionState.SetBool(StartSceneOverriddenKey, true);
        SessionState.SetBool(TutorialSession.EditorRequestKey, true);
        EditorApplication.isPlaying = true;
    }

    [InitializeOnLoadMethod]
    private static void RegisterPlayModeHook()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    private static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.EnteredEditMode) return;

        SessionState.EraseBool(TutorialSession.EditorRequestKey);
        if (SessionState.GetBool(StartSceneOverriddenKey, false))
        {
            SessionState.EraseBool(StartSceneOverriddenKey);
            EditorSceneManager.playModeStartScene = null;
        }

        TutorialSequence sequence = TutorialSession.LoadSequence();
        if (sequence != null) AssetDatabase.SaveAssetIfDirty(sequence);
    }

    private void OnEnable() => SceneView.duringSceneGui += OnSceneGui;
    private void OnDisable() => SceneView.duringSceneGui -= OnSceneGui;

    // 진행 중인 단계가 바뀌면 창도 따라가야 하므로 플레이 중에는 주기적으로 다시 그린다.
    private void OnInspectorUpdate()
    {
        if (Application.isPlaying) Repaint();
    }

    private void OnGUI()
    {
        TutorialDirector director = Application.isPlaying ? TutorialDirector.Instance : null;
        TutorialSequence sequence = director != null ? director.Sequence : TutorialSession.LoadSequence();
        if (sequence == null)
        {
            EditorGUILayout.HelpBox("Resources/Tutorial/TutorialSequence 에셋이 없습니다.", MessageType.Error);
            return;
        }

        if (_serialized == null || _serialized.targetObject != sequence)
            _serialized = new SerializedObject(sequence);
        _serialized.Update();
        SerializedProperty steps = _serialized.FindProperty("steps");

        if (director != null && director.DisplayedIndex >= 0)
            _selected = director.DisplayedIndex;
        _selected = Mathf.Clamp(_selected, 0, Mathf.Max(steps.arraySize - 1, 0));

        DrawPlayControls(director);
        DrawStepSelector(steps, director);

        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        if (_selected < steps.arraySize)
            DrawChildren(steps.GetArrayElementAtIndex(_selected));
        EditorGUILayout.EndScrollView();

        if (_serialized.ApplyModifiedProperties())
            SceneView.RepaintAll();

        if (GUILayout.Button("전투 구성/공통 설정 열기"))
            Selection.activeObject = sequence;
    }

    private static void DrawPlayControls(TutorialDirector director)
    {
        if (director == null)
        {
            using (new EditorGUI.DisabledScope(Application.isPlaying))
                if (GUILayout.Button("튜토리얼 플레이", GUILayout.Height(28)))
                    EditorApplication.delayCall += PlayTutorial;
            EditorGUILayout.HelpBox("플레이 중에 Scene 뷰에서 하이라이트(노랑)와 설명창(하늘색)을 끌어 옮길 수 있습니다.", MessageType.Info);
            return;
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(!director.IsPreviewing))
                if (GUILayout.Button("미리보기 끝내기")) director.EndPreview();
            if (GUILayout.Button("처음부터 다시")) director.Restart();
        }
        if (director.IsPreviewing)
            EditorGUILayout.HelpBox("배치만 미리 보는 중입니다. 전투 상황은 이 단계 시점과 다를 수 있습니다.", MessageType.Warning);
    }

    private void DrawStepSelector(SerializedProperty steps, TutorialDirector director)
    {
        int next = _selected;
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(_selected <= 0))
                if (GUILayout.Button("◀ 이전")) next--;
            GUILayout.Label($"{(steps.arraySize == 0 ? 0 : _selected + 1)} / {steps.arraySize}",
                EditorStyles.centeredGreyMiniLabel);
            using (new EditorGUI.DisabledScope(_selected >= steps.arraySize - 1))
                if (GUILayout.Button("다음 ▶")) next++;
        }

        // 진행 중에 단계 수가 바뀌면 진행 번호가 어긋나므로 추가/삭제는 플레이 밖에서만 한다.
        if (director == null)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("뒤에 단계 추가(복제)"))
                {
                    int at = steps.arraySize == 0 ? 0 : _selected;
                    steps.InsertArrayElementAtIndex(at);
                    next = steps.arraySize == 1 ? 0 : at + 1;
                }
                using (new EditorGUI.DisabledScope(steps.arraySize == 0))
                    if (GUILayout.Button("이 단계 삭제"))
                        steps.DeleteArrayElementAtIndex(_selected);
            }
        }

        if (next == _selected) return;
        GUI.FocusControl(null);
        _selected = next;
        if (director != null) director.Preview(next);
        SceneView.RepaintAll();
    }

    private static void DrawChildren(SerializedProperty property)
    {
        SerializedProperty child = property.Copy();
        SerializedProperty end = property.GetEndProperty();
        for (bool enter = true; child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end); enter = false)
            EditorGUILayout.PropertyField(child, true);
    }

    private void OnSceneGui(SceneView view)
    {
        TutorialDirector director = Application.isPlaying ? TutorialDirector.Instance : null;
        if (director == null || director.DisplayedIndex < 0) return;

        TutorialSequence sequence = director.Sequence;
        TutorialStep step = sequence.steps[director.DisplayedIndex];

        if (step.target != TutorialTarget.None
            && EditRect(_highlightHandle, director.GetHighlightRect(step), Color.yellow, "하이라이트", out Rect highlight))
        {
            Rect target = director.GetTargetRect(step);
            Record(sequence);
            step.highlightOffset = highlight.center - target.center;
            step.highlightPadding = (highlight.size - target.size) * 0.5f;
        }

        if (EditRect(_messageHandle, director.GetMessageRect(step), Color.cyan, "설명창", out Rect message))
        {
            Record(sequence);
            step.messageOffset = message.center - director.GetMessageOrigin(step);
            step.messageSize = message.size;
        }
    }

    private static void Record(TutorialSequence sequence)
    {
        Undo.RecordObject(sequence, "Edit Tutorial Step");
        EditorUtility.SetDirty(sequence);
    }

    // 변의 점을 끌면 크기, 가운데 사각형을 끌면 위치가 바뀐다.
    private static bool EditRect(BoxBoundsHandle handle, Rect rect, Color color, string label, out Rect result)
    {
        handle.axes = PrimitiveBoundsHandle.Axes.X | PrimitiveBoundsHandle.Axes.Y;
        handle.SetColor(color);
        handle.center = rect.center;
        handle.size = rect.size;

        EditorGUI.BeginChangeCheck();
        handle.DrawHandle();
        Vector2 center = handle.center;
        Vector2 size = handle.size;

        using (new Handles.DrawingScope(color))
        {
            Vector3 position = center;
            Vector3 moved = Handles.FreeMoveHandle(position, HandleUtility.GetHandleSize(position) * 0.1f,
                Vector3.zero, Handles.RectangleHandleCap);
            center = moved;
            Handles.Label(new Vector3(rect.xMin, rect.yMax), label);
        }

        result = new Rect(center - size * 0.5f, size);
        return EditorGUI.EndChangeCheck();
    }
}
