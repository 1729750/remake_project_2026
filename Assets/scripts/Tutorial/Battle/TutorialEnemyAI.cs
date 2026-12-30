using System;
using System.Collections.Generic;
using UnityEngine;

// 정해진 턴에 정해진 행동만 하는 튜토리얼용 적 AI. 대본에 없는 턴에는 아무것도 하지 않고,
// 대본의 마지막 턴이 지나면 afterScript에 판단을 넘긴다(비워두면 계속 가만히 있는다).
[CreateAssetMenu(fileName = "TutorialEnemyAI", menuName = "Scriptable Objects/EnemyAI/Tutorial")]
public class TutorialEnemyAI : EnemyAIBehavior
{
    [Serializable]
    public struct ScriptedAction
    {
        [Tooltip("몇 번째 턴인지(첫 턴 = 1).")]
        [Min(1)] public int turn;
        [Tooltip("0~3: 손패 카드 사용, 4: 방어, 6: 방어 해제")]
        [Range(0, 6)] public int action;
    }

    [SerializeField] private List<ScriptedAction> script = new List<ScriptedAction>();
    [SerializeField] private EnemyAIBehavior afterScript;

    // 매 프레임 불리지만, 낸 카드의 슬롯은 다음 턴까지 비어 있으므로 같은 행동이 반복되지 않는다.
    public override int Decide(in BattleSnapshot snapshot)
    {
        int turn = snapshot.CurrentTurn + 1;
        int lastTurn = 0;
        foreach (ScriptedAction entry in script)
        {
            lastTurn = Mathf.Max(lastTurn, entry.turn);
            if (entry.turn == turn && CanDo(entry.action, snapshot))
                return entry.action;
        }

        return turn > lastTurn && afterScript != null ? afterScript.Decide(snapshot) : ActionNone;
    }

    // 낼 수 없는 카드를 고르면 매 프레임 거부음이 울리므로 미리 거른다.
    private static bool CanDo(int action, in BattleSnapshot snapshot)
    {
        if (action > ActionPlayCard3) return true;
        CardInstance card = snapshot.SelfHand[action];
        return card != null && snapshot.SelfQueueHasFreeSlot && card.GetCost() <= snapshot.SelfCost;
    }
}
