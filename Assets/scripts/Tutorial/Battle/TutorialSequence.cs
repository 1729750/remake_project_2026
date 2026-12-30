using System.Collections.Generic;
using UnityEngine;

// 튜토리얼 전투 한 판의 구성: 양쪽 캐릭터(덱은 섞지 않고 적힌 순서대로 뽑는다), 단계 목록, 하이라이트 모양.
// 설명창의 그림/글꼴/글씨 크기는 Resources/Prefabs/TutorialManager 프리팹에서 바꾼다.
// 단계의 위치/크기는 Tools > Tutorial > Step Editor로 플레이 중에 조정한다. 에셋이라 플레이를 꺼도 값이 남는다.
[CreateAssetMenu(fileName = "TutorialSequence", menuName = "Scriptable Objects/TutorialSequence")]
public class TutorialSequence : ScriptableObject
{
    public CharacterData player;
    public CharacterData enemy;
    public List<TutorialStep> steps = new List<TutorialStep>();

    [Header("하이라이트 모양")]
    public Color dimColor = new Color(0f, 0f, 0f, 0.7f);
    public Color frameColor = new Color(1f, 0.85f, 0.2f, 1f);
    public float frameThickness = 0.08f;

    [Header("공통 문구")]
    public string continueHint = "Space 또는 클릭";
    [Tooltip("비워두면 마지막 단계가 끝나는 대로 타이틀로 돌아간다.")]
    [TextArea] public string winMessage = "튜토리얼 완료!";
    [TextArea] public string loseMessage = "다시 도전해봐요!";
}
