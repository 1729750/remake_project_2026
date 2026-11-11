using System.Collections.Generic;
using UnityEngine;

// 완전 방어 AI. 상대 큐의 막을 수 있는 공격을 하나도 흘리지 않는 것을 최우선으로 한다.
// 1) 아직 덜 막힌(uncovered) 공격이 있으면, 낼 수 있는 방어 카드 중 그것을 다 막는 가장 효율적인 카드를
//    점수/코스트 효율과 무관하게 바로 낸다. 방어 카드는 그 공격이 떨어질 때까지 큐에 살아 있어야 하므로
//    (쿨다운 ≥ 남은 턴) 지금 내도 못 막는 카드는 고르지 않는다 — 그런 공격은 2)의 예약으로 대비한다.
// 2) 막을 수 있는 방어 카드가 손패에 있는데 코스트가 모자라면 그만큼 코스트를 남겨 둔다(Reserve). 기본 AI와
//    달리 피해가 작아도(1 이상) 예약한다.
// 3) 다 막았거나 더는 막을 수 없으면 기본 AI 점수로 카드를 고른다 — 남는 코스트로는 공격도 한다.
// 4) 카드로 못 막은 피해가 이번 턴 종료에 떨어지면 크기와 무관하게 턴 막바지에 방어 자세를 취한다.
// 5) guardOnlyThreshold 이하의 작은 공격은 카드를 쓰지 않고 4)의 방어 자세로만 받는다 — 방어 카드가 공격보다
//    코스트 효율이 나빠서, 작은 공격까지 카드로 막으면 공격할 코스트가 남지 않아 결국 진다.
[CreateAssetMenu(fileName = "FortressEnemyAI", menuName = "Scriptable Objects/Enemy AI/Fortress")]
public class FortressEnemyAI : DefaultEnemyAI
{
    [SerializeField, Tooltip("턴 남은 시간이 이 비율 이하일 때 방어 자세를 취한다.")]
    private float fortressGuardLateTurnRatio = 0.35f;

    [SerializeField, Tooltip("상대가 새로 낸 카드를 알아차리기까지 걸리는 시간(초). 기본 AI보다 빠르다.")]
    private float fortressReactionDelay = 0.2f;

    [SerializeField, Tooltip("이 피해 이하인 공격은 카드 대신 방어 자세(피해 절반, 회복 -1)로만 받는다. 방어 카드는 코스트 1당 3.3을 막지만 자세는 코스트 1로 그 절반을 막아, 작은 공격에 카드를 쓰면 공격할 코스트가 말라버린다. 0이면 모든 공격을 카드로 막는다.")]
    private float guardOnlyThreshold = 10f;

    protected override float ReactionDelay => fortressReactionDelay;

    // 카드로 막을 대상: 자세로 받을 작은 공격을 뺀 위협들.
    // 장기전에선(LateGameFactor) 문턱을 올려 방어를 줄이고 공격으로 끝을 낸다.
    private List<Hit> CardThreats(in BattleSnapshot snapshot, List<Hit> threats)
    {
        if (guardOnlyThreshold <= 0f) return threats;
        float threshold = guardOnlyThreshold * LateGameFactor(snapshot);
        return threats.FindAll(t => t.Damage > threshold);
    }

    protected override int ChooseBestCardIndex(in BattleSnapshot snapshot)
    {
        int block = ChooseBlockingCardIndex(snapshot);
        if (block >= 0) return block;
        return base.ChooseBestCardIndex(snapshot);
    }

    // 막는 카드 고르기: 남은 uncovered를 전부(또는 가장 많이) 막는 카드들 중 코스트 1당 막는 양이 가장
    // 큰 것 — 10짜리 공격에 25짜리 방어를 쓰는 식의 낭비를 줄여 남는 코스트를 공격에 돌린다.
    // 다 막을 수 있는 카드가 하나라도 있으면 그중에서만 고른다.
    private int ChooseBlockingCardIndex(in BattleSnapshot snapshot)
    {
        List<Hit> cardThreats = CardThreats(snapshot, Ctx.Threats);
        float before = Uncovered(cardThreats, Ctx.MyShields);
        if (before <= 0f) return -1;

        CardInstance[] hand = snapshot.SelfHand;
        int bestIndex = -1;
        bool bestFull = false;
        float bestEfficiency = 0f;
        for (int i = 0; i < hand.Length; i++)
        {
            CardInstance card = hand[i];
            if (card == null || PreviewCost(snapshot, card) > snapshot.SelfCost) continue;

            float after = UncoveredWith(snapshot, card, cardThreats);
            float reduction = before - after;
            if (reduction <= 0f) continue;
            bool full = after <= 0f;
            float efficiency = reduction / Mathf.Max(card.GetCost(), 0.5f);
            if (bestIndex < 0 || (full && !bestFull) || (full == bestFull && efficiency > bestEfficiency))
            {
                bestIndex = i;
                bestFull = full;
                bestEfficiency = efficiency;
            }
        }
        return bestIndex;
    }

    // card를 지금 낸다고 가정했을 때 남는 uncovered 피해. Defend(방어도)는 쿨다운 동안 유지되는 방패로,
    // Guard는 유지 기간 동안 떨어지는 공격을 절반으로, LastStand는 맞을 때마다 방어도를 주는 것으로 근사한다.
    private float UncoveredWith(in BattleSnapshot snapshot, CardInstance card, List<Hit> baseThreats)
    {
        int duration = Mathf.Max(card.GetCooldown(), 1);
        var shields = new List<Shield>(Ctx.MyShields);
        var threats = new List<Hit>(baseThreats);
        foreach (CardEffect cardEffect in card.GetEffects())
        {
            if (cardEffect.GetTarget(snapshot.Self) != snapshot.Self) continue;
            switch (cardEffect.GetEffect().GetEffectType())
            {
                case EffectType.Defend:
                    shields.Add(new Shield { Expiry = duration, Amount = PreviewMagnitude(snapshot.Self, snapshot.Self, cardEffect) });
                    break;
                case EffectType.Guard:
                    for (int i = 0; i < threats.Count; i++)
                    {
                        if (threats[i].Turn > duration) continue;
                        Hit halved = threats[i];
                        halved.Damage *= 0.5f;
                        threats[i] = halved;
                    }
                    break;
                case EffectType.LastStand:
                    // 첫 공격은 그대로 맞고, 그 뒤 공격부터 magnitude씩 막는다고 본다.
                    int hits = 0;
                    foreach (Hit threat in threats) if (threat.Turn <= duration) hits++;
                    if (hits >= 2)
                        shields.Add(new Shield { Expiry = duration, Amount = cardEffect.GetEffect().GetMagnitude() * (hits - 1) });
                    break;
            }
        }
        return Uncovered(threats, shields);
    }

    // 막을 카드를 낼 코스트를 미리 남겨 둔다: 아직 덜 막힌 공격이 하나라도 있으면(피해 크기와 무관하게)
    // 그 공격이 떨어지기 전까지 회복할 코스트를 감안해, 손패의 가장 싼 방어 카드 몫을.
    protected override int ComputeReserve(in BattleSnapshot snapshot, Context ctx)
    {
        int cheapest = int.MaxValue;
        foreach (CardInstance card in snapshot.SelfHand)
            if (card != null && ProvidesDefense(card)) cheapest = Mathf.Min(cheapest, card.GetCost());
        if (cheapest == int.MaxValue) return 0;

        int reserve = 0;
        List<Hit> cardThreats = CardThreats(snapshot, ctx.Threats);
        foreach (Hit threat in cardThreats)
        {
            if (!threat.Blockable || UncoveredOf(threat, cardThreats, ctx.MyShields) <= 0f) continue;
            reserve = Mathf.Max(reserve, cheapest - 2 * (threat.Turn - 1));
        }
        return reserve;
    }

    protected override int DecideGuard(in BattleSnapshot snapshot)
    {
        float uncoveredNow = 0f;
        foreach (Hit threat in Ctx.Threats)
            if (threat.Turn <= 1 && threat.Blockable)
                uncoveredNow += UncoveredOf(threat, Ctx.Threats, Ctx.MyShields);

        bool wantGuard = uncoveredNow >= 1f;
        if (wantGuard && !snapshot.SelfIsGuarding && snapshot.RemainingTurnTime <= snapshot.TurnDuration * fortressGuardLateTurnRatio)
            return ActionDefend;
        if (!wantGuard && snapshot.SelfIsGuarding)
            return ActionStopDefend;
        return ActionNone;
    }
}
