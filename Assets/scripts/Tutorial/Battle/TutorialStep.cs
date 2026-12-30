using System;
using UnityEngine;

// 튜토리얼 한 단계. 언제 멈추고(trigger), 무엇을 강조하고(target), 뭐라고 안내하고(message),
// 무엇을 해야 넘어가는지(requiredAction)를 담는다. TutorialSequence 에셋 안에 직렬화된다.
// 순서가 바뀌면 에셋에 저장된 값의 의미가 달라지므로, 아래 enum들은 항상 맨 뒤에만 추가할 것.
[Serializable]
public class TutorialStep
{
    [Tooltip("편집할 때 알아보기 위한 이름. 게임에는 나오지 않는다.")]
    public string name = "새 단계";

    [Header("시작 조건")]
    public TutorialTrigger trigger = TutorialTrigger.Immediately;
    [Tooltip("trigger가 TurnReached일 때, 몇 번째 턴인지(첫 턴 = 1).")]
    [Min(1)] public int turn = 1;
    [Tooltip("이 단계를 기다리는 동안(전투가 흐르는 중) 플레이어 조작을 막는다.")]
    public bool lockInputWhileWaiting = true;
    [Tooltip("전투를 멈춘 뒤 안내를 띄우기까지의 시간(초). 카드 이동 연출이 끝나길 기다릴 때 쓴다.")]
    [Min(0f)] public float showDelay;

    [Header("하이라이트")]
    public TutorialTarget target = TutorialTarget.None;
    [Tooltip("손패/큐 카드가 대상일 때 몇 번째 슬롯인지(첫 슬롯 = 0).")]
    [Range(0, 3)] public int targetSlot;
    public Vector2 highlightOffset;
    [Tooltip("대상 크기에서 상하좌우로 더 넓히는 여백. ScreenArea는 대상 크기가 0이라 이 값이 곧 절반 크기다.")]
    public Vector2 highlightPadding = new Vector2(0.15f, 0.15f);

    [Tooltip("지정하면 전투 화면을 이 그림으로 덮는다. 보상/적 선택처럼 전투 밖의 화면을 설명할 때 쓴다.")]
    public Sprite backdrop;

    [Header("설명창")]
    [Tooltip("{turnDuration}은 실제 턴 길이(초)로 바뀐다.")]
    [TextArea(2, 5)] public string message;
    [Tooltip("설명창 왼쪽의 그림. 비워두면 그 자리까지 글이 채운다.")]
    public Sprite icon;
    [Tooltip("켜면 대상이 아니라 화면 중앙을 기준으로 위치를 잡는다.")]
    public bool messageFromScreenCenter;
    public Vector2 messageOffset = new Vector2(0f, 2.5f);
    public Vector2 messageSize = new Vector2(5f, 1.4f);

    [Header("넘어가는 조건")]
    public TutorialAction requiredAction = TutorialAction.Continue;
    [Tooltip("requiredAction이 PlayCard일 때 내야 하는 손패 슬롯(첫 슬롯 = 0).")]
    [Range(0, 3)] public int actionSlot;
    [Tooltip("설명창 구석에 작게 띄우는 조작 안내. 비워두면 Continue일 때만 공통 문구가 나온다.")]
    public string actionHint;
}

public enum TutorialTrigger
{
    Immediately,          // 앞 단계가 끝나면 곧바로(전투를 다시 흘리지 않고) 이어진다
    TurnReached,
    PlayerQueueHasCard,
    PlayerQueueEmpty,
    EnemyQueueHasCard,
    EnemyAttackImminent,  // 이번 턴이 끝날 때 적의 공격 카드가 발동한다
    BattleWon,            // 전투에서 이긴 뒤
}

public enum TutorialTarget
{
    None,
    ScreenArea,           // 화면 중앙 기준의 임의 사각형
    PlayerHandCard,
    PlayerHandCardCost,
    PlayerHandCardCooldown,
    PlayerHandCardEffects,
    PlayerQueueCard,
    EnemyHandCard,
    EnemyQueueCard,
    PlayerHp,
    EnemyHp,
    PlayerCost,
    EnemyCost,
    PlayerDefense,
    EnemyDefense,
    PlayerEffects,
    EnemyEffects,
    TurnTimer,
    CooldownScale,
    HpBars,               // 양쪽 HP바 전체
    PlayerHand,           // 손패 네 장 전체
}

public enum TutorialAction
{
    Continue,             // Space/Enter/Z/마우스 클릭
    PlayCard,
    Defense,
    Redraw,
}
