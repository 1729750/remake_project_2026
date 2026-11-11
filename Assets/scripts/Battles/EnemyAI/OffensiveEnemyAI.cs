using System.Collections.Generic;
using UnityEngine;

// 공격 우선 AI. DefaultEnemyAI의 타임라인 평가를 그대로 쓰되 두 가지가 다르다.
// 1) 완전 탐욕적이지 않다: 낼 수 있는 카드(그리고 "이번엔 안 낸다")의 점수를 softmax로 확률화해 하나를
//    뽑는다. 공격 점수는 attackBias배, 방어 계열은 defenseBias배로 기울여서 대체로 공격을 고르지만,
//    가끔은 다른 수도 둔다. 같은 상황(턴/손패/코스트/상대 큐가 그대로)에서는 다시 굴리지 않는다 — 매
//    프레임 굴리면 결국 확률이 0이 아닌 모든 수가 나와버리기 때문이다.
// 2) 상대 공격을 전부 막으려 하지 않는다: 상대 큐의 공격 카드마다 처음 알아차릴 때 "이걸 막을지"를
//    한 번 굴린다(기본 확률 + 피해가 클수록/치명적일수록 높아짐). 막지 않기로 한 공격은 위협 목록에서
//    빼고 판단하므로, 그만큼 방어 카드/방어 자세/코스트 예약을 하지 않고 공격에 쓴다.
[CreateAssetMenu(fileName = "OffensiveEnemyAI", menuName = "Scriptable Objects/Enemy AI/Offensive")]
public class OffensiveEnemyAI : DefaultEnemyAI
{
    [SerializeField, Tooltip("공격 계열 효과 점수 배율.")]
    private float attackBias = 1.5f;
    [SerializeField, Tooltip("방어 계열(Defend/Harden/Guard/LastStand) 효과 점수 배율.")]
    private float defenseBias = 0.7f;
    [SerializeField, Tooltip("softmax 온도(점수 단위 = 피해량). 클수록 덜 탐욕적이다.")]
    private float temperature = 4f;
    [SerializeField, Tooltip("상대 공격 하나를 막으려 할 기본 확률.")]
    private float baseBlockChance = 0.3f;
    [SerializeField, Tooltip("현재 체력 대비 피해 비율이 1일 때 더해지는 막을 확률(비율에 비례).")]
    private float blockChancePerHealthRatio = 1.2f;
    [SerializeField, Tooltip("그 공격만으로 죽을 수 있으면 이 확률로 막으려 한다.")]
    private float lethalBlockChance = 0.95f;

    private readonly Dictionary<CardInstance, bool> _willBlock = new Dictionary<CardInstance, bool>();
    private int _rolledStateKey;
    private int _rolledChoice = -1;
    private bool _hasRoll;

    protected override float GetEffectWeight(EffectType type)
    {
        if (Effect.IsAttackType(type)) return attackBias;
        switch (type)
        {
            case EffectType.Defend:
            case EffectType.Harden:
            case EffectType.Guard:
            case EffectType.LastStand:
                return defenseBias;
            default:
                return 1f;
        }
    }

    protected override void AdjustContext(in BattleSnapshot snapshot, Context ctx)
    {
        // 큐를 떠난 카드의 판단은 지운다(같은 카드가 다음에 다시 큐에 오면 새로 굴린다).
        var stale = new List<CardInstance>();
        foreach (CardInstance card in _willBlock.Keys)
            if (System.Array.IndexOf(snapshot.OpponentQueue, card) < 0) stale.Add(card);
        foreach (CardInstance card in stale) _willBlock.Remove(card);

        float health = Mathf.Max(snapshot.SelfHealth, 1);
        ctx.Threats.RemoveAll(threat =>
        {
            if (!threat.Blockable || threat.Source == null) return false;
            if (!_willBlock.TryGetValue(threat.Source, out bool block))
            {
                float chance = threat.Damage >= health
                    ? lethalBlockChance
                    : Mathf.Clamp01(baseBlockChance + blockChancePerHealthRatio * threat.Damage / health);
                block = Random.value < chance;
                _willBlock[threat.Source] = block;
            }
            return !block;
        });
    }

    protected override int ChooseBestCardIndex(in BattleSnapshot snapshot)
    {
        int key = StateKey(snapshot);
        if (_hasRoll && key == _rolledStateKey)
            return IsPlayable(snapshot, _rolledChoice >= 0 ? snapshot.SelfHand[_rolledChoice] : null) ? _rolledChoice : -1;

        _hasRoll = true;
        _rolledStateKey = key;
        _rolledChoice = RollChoice(snapshot);
        if (_rolledChoice < 0) _rolledChoice = ChooseCycleCardIndex(snapshot);
        return _rolledChoice;
    }

    // "안 낸다"(점수 = playThreshold)를 포함한 후보들 중 softmax로 하나를 뽑는다. 점수가 playThreshold
    // 이하인 카드는 후보에서 뺀다(손해인 수를 무작위로 두지는 않는다).
    private int RollChoice(in BattleSnapshot snapshot)
    {
        CardInstance[] hand = snapshot.SelfHand;
        var indices = new List<int> { -1 };
        var scores = new List<float> { PlayThreshold };
        float max = PlayThreshold;
        for (int i = 0; i < hand.Length; i++)
        {
            if (!IsPlayable(snapshot, hand[i])) continue;
            float score = ScoreCard(snapshot, hand[i]);
            if (score <= PlayThreshold) continue;
            indices.Add(i);
            scores.Add(score);
            max = Mathf.Max(max, score);
        }
        if (indices.Count == 1) return -1;

        float t = Mathf.Max(temperature, 0.01f);
        float total = 0f;
        var weights = new float[scores.Count];
        for (int i = 0; i < scores.Count; i++)
        {
            weights[i] = Mathf.Exp((scores[i] - max) / t);
            total += weights[i];
        }
        float roll = Random.value * total;
        for (int i = 0; i < weights.Length; i++)
        {
            roll -= weights[i];
            if (roll <= 0f) return indices[i];
        }
        return indices[indices.Count - 1];
    }

    // 판단을 다시 굴려야 하는 상황 변화(턴, 내 코스트, 내 손패/큐, 상대 큐 구성)를 하나의 정수로 요약한다.
    private static int StateKey(in BattleSnapshot snapshot)
    {
        unchecked
        {
            int h = snapshot.CurrentTurn * 397 ^ snapshot.SelfCost;
            foreach (CardInstance card in snapshot.SelfHand) h = h * 31 + (card?.GetHashCode() ?? 0);
            foreach (CardInstance card in snapshot.SelfQueue) h = h * 31 + (card?.GetHashCode() ?? 0);
            foreach (CardInstance card in snapshot.OpponentQueue) h = h * 31 + (card?.GetHashCode() ?? 0);
            return h;
        }
    }
}
