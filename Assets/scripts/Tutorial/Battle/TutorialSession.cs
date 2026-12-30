using UnityEngine;
using UnityEngine.SceneManagement;

// "다음에 열리는 SinglePlayMode는 튜토리얼로 시작하라"는 요청을 씬 너머로 전달한다.
public static class TutorialSession
{
    // 에디터 도구가 Play를 누르기 전에 남기는 요청(static 값은 도메인 리로드로 사라질 수 있다).
    public const string EditorRequestKey = "Tutorial.PlayRequested";

    private const string SequencePath = "Tutorial/TutorialSequence";
    private const string BattleSceneName = "SinglePlayMode";
    private static bool _requested;

    // 메뉴 버튼 등에서 튜토리얼을 시작할 때 부른다.
    public static void Launch()
    {
        _requested = true;
        SceneManager.LoadScene(BattleSceneName);
    }

    // 요청은 한 번만 유효하다. 튜토리얼이 끝난 뒤 여는 일반 플레이에 남지 않게 읽으면서 지운다.
    public static bool ConsumeRequest()
    {
        bool requested = _requested;
        _requested = false;
#if UNITY_EDITOR
        requested |= UnityEditor.SessionState.GetBool(EditorRequestKey, false);
        UnityEditor.SessionState.EraseBool(EditorRequestKey);
#endif
        return requested;
    }

    public static TutorialSequence LoadSequence() => Resources.Load<TutorialSequence>(SequencePath);
}
