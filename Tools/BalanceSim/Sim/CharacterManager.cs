// Assets/scripts/Battles/CharacterManager.cs의 헤드리스 사본 — 화면(HP바/아이콘/방어 표시기)·입력·사운드만
// 빼고 전투 규칙(코스트 회복, 방어 자세, 방어도 소모, 큐 편입, 효과 적용)은 원본과 한 줄씩 대응하도록 옮겼다.
// 원본 규칙을 바꾸면 여기도 같이 고쳐야 한다(링크가 아니라 사본인 유일한 전투 규칙 파일).
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class CharacterManager
{
    public const int MaxCost = 15;

    private int _maxHealth = 100;
    private List<CardInstance> _deck = new List<CardInstance>();
    private int _health;
    private int _cost;
    private List<Effect> _effects = new List<Effect>();
    private int _bonusDefense;
    private HandManager _handManager;
    private QueueManager _queueManager;
    private bool _isGuard;
    private int tickSpeed = 1;
    private EnemyAIBehavior enemyAI;

    public GameObject gameObject { get; } = new GameObject();

    // ── 통계(시뮬레이터 전용) ──
    public int StatDamageTaken;
    public int StatBlocked;
    public int StatCardsPlayed;
    public int StatAttackCardsPlayed;
    public int StatGuardTurns;
    public int StatEnergyWasted;

    public CharacterManager(string name)
    {
        gameObject.name = name;
        _queueManager = new QueueManager(null, null);
        _handManager = new HandManager(this, null, false, null, null);
    }

    public bool GetIsGuard() => _isGuard;
    public void ChangeTickSpeed(int delta) => tickSpeed += delta;

    public void CharacterInit(CardDefinition[] deck, int maxHealth, EnemyAIBehavior ai)
    {
        _maxHealth = maxHealth;
        _isGuard = false;
        tickSpeed = 1;
        enemyAI = ai;
        _effects.Clear();
        _deck = new List<CardInstance>();
        _health = _maxHealth;
        _cost = 0;
        _bonusDefense = 0;
        _handManager.ClearHand();
        _queueManager.ClearQueue();

        foreach (var def in deck) _deck.Add(new CardInstance(def, this));
        ShuffleDeck();
        _handManager.FillHand();
    }

    private void ShuffleDeck()
    {
        for (int i = _deck.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (_deck[i], _deck[j]) = (_deck[j], _deck[i]);
        }
    }

    public void OnTurnStart()
    {
        for (int i = _effects.Count - 1; i >= 0; i--)
            _effects[i].OnTurnStarted(this);
        int healEnergyAmount = 2;
        if (_isGuard) { healEnergyAmount--; StatGuardTurns++; }
        if (_cost >= 10) healEnergyAmount--;
        int before = _cost;
        EnergyHeal(healEnergyAmount);
        StatEnergyWasted += Mathf.Max(0, healEnergyAmount - (_cost - before));
        _handManager.UseCard();
        _handManager.FillHand();
    }

    public void TickQueue() => _queueManager.TickCooldowns(tickSpeed);
    public void ResolveReadyCards(bool continuousCards) => _queueManager.ResolveReadyCards(this, continuousCards);

    public void TickTurnEndEffects()
    {
        foreach (Effect effect in _effects.ToArray())
            if (_effects.Contains(effect))
                effect.OnTurnEnded(this);
    }

    public void OnTurnEnd() { }

    // 링크된 HandManager의 손패 클릭 처리용. 시뮬레이션에는 마우스가 없으니 항상 false라 SelectCard도 불리지 않는다.
    public bool IsPointerInputActive() => false;
    public void SelectCard(int index) { }

    public void UpdateAi()
    {
        if (BattleManager.Instance == null || BattleManager.Instance.CurrentState != BattleState.Turn) return;
        if (enemyAI == null) return;
        BattleSnapshot snapshot = BattleManager.Instance.BuildSnapshot(this);
        ApplyAiAction(enemyAI.Decide(snapshot));
    }

    private void ApplyAiAction(int action)
    {
        switch (action)
        {
            case EnemyAIBehavior.ActionPlayCard0:
            case EnemyAIBehavior.ActionPlayCard1:
            case EnemyAIBehavior.ActionPlayCard2:
            case EnemyAIBehavior.ActionPlayCard3:
            {
                var hand = _handManager.GetHand();
                if (action >= hand.Length || hand[action] == null) return;
                _isGuard = false;
                CardInstance card = hand[action];
                if (_handManager.UseCardImmediately(action))
                {
                    StatCardsPlayed++;
                    if (card.GetEffects().Any(e => e.IsAttackEffect())) StatAttackCardsPlayed++;
                }
                break;
            }
            case EnemyAIBehavior.ActionDefend:
                _isGuard = true;
                break;
            case EnemyAIBehavior.ActionStopDefend:
                _isGuard = false;
                break;
        }
    }

    public int getmaxHealth() => _maxHealth;
    public int GetHealth() => _health;

    public int GetDefense()
    {
        int total = _bonusDefense;
        foreach (CardInstance queued in GetQueue())
        {
            if (queued == null) continue;
            foreach (CardEffect cardEffect in queued.GetEffects())
                if (cardEffect.GetEffect().GetEffectType() == EffectType.Defend)
                    total += queued.GetQueuedMagnitude(cardEffect);
        }
        return total;
    }

    public void AddBonusDefense(int amount) => _bonusDefense = Mathf.Max(0, _bonusDefense + amount);

    public int GetCost() => _cost;
    public Effect[] GetEffects() => _effects.ToArray();
    public Effect[] GetEffectPrioritize() => _effects.OrderByDescending(e => e.GetEffectPriority()).ToArray();

    public int Attacked(int damage)
    {
        if (_isGuard) damage /= 2;
        TakeDamage(damage);
        return Mathf.Max(damage, 0);
    }

    public void TakeDamage(int amount)
    {
        if (amount <= 0) return;
        _health -= amount;
        StatDamageTaken += amount;
        foreach (Effect effect in GetEffectPrioritize())
            effect.OnDamaged(this, amount);
        if (_health <= 0 && BattleManager.Instance != null)
            BattleManager.Instance.NotifyDefeat(this);
    }

    public void Heal(int amount) => _health += amount;

    public void EnergyHeal(int amount)
    {
        if (amount > 0)
        {
            int drain = 0;
            foreach (Effect effect in _effects)
                if (effect is EnergyDrainEffect) drain += effect.GetMagnitude();
            amount = Mathf.Max(0, amount - drain);
        }
        _cost = Mathf.Clamp(_cost + amount, 0, MaxCost);
    }

    private int ConsumeDefense(int incomingDamage)
    {
        int consumedTotal = 0;
        foreach (CardInstance queued in GetQueue())
        {
            if (queued == null || incomingDamage <= 0) continue;
            foreach (CardEffect cardEffect in queued.GetEffects())
            {
                if (incomingDamage <= 0) break;
                if (cardEffect.GetEffect().GetEffectType() != EffectType.Defend) continue;
                int consumed = queued.ConsumeQueuedMagnitude(cardEffect, incomingDamage);
                incomingDamage -= consumed;
                consumedTotal += consumed;
            }
        }
        if (incomingDamage > 0 && _bonusDefense > 0)
        {
            int consumed = Mathf.Min(_bonusDefense, incomingDamage);
            _bonusDefense -= consumed;
            incomingDamage -= consumed;
            consumedTotal += consumed;
        }
        StatBlocked += consumedTotal;
        return incomingDamage;
    }

    public void PlayCard(CardInstance card)
    {
        card.Play(this);
        foreach (CardEffect cardEffect in card.GetEffects())
            if (cardEffect.GetEffect().GetEffectType() == EffectType.Disposable)
                return;
        ReturnToDeck(card);
    }

    public bool QueueCard(CardInstance card, GameObject cardObject)
    {
        if (_cost < card.GetCost() || !_queueManager.HasFreeSlot()) return false;
        if (!_queueManager.AddCard(card, cardObject)) return false;
        card.Use();
        card.EnterQueue(this);
        _cost -= card.GetCost();
        return true;
    }

    public CardInstance[] GetQueue() => _queueManager.GetQueue();
    public CardInstance[] GetHand() => _handManager.GetHand();
    public IReadOnlyList<CardInstance> GetDeck() => _deck;
    public bool QueueHasFreeSlot() => _queueManager.HasFreeSlot();

    public CardInstance DrawCard()
    {
        if (_deck.Count == 0) return null;
        var card = _deck[0];
        _deck.RemoveAt(0);
        return card;
    }

    public void ReturnToDeck(CardInstance card) => _deck.Add(card);
    public void InsertIntoDeckRandomly(CardInstance card) => _deck.Insert(Random.Range(0, _deck.Count + 1), card);
    public bool RemoveFromDeck(CardInstance card) => _deck.Remove(card);
    public void AddEffect(Effect effect) => _effects.Add(effect);

    public void RemoveEffect<T>() where T : Effect
    {
        for (int i = 0; i < _effects.Count; i++)
        {
            if (_effects[i] is T)
            {
                _effects[i].OnExpired(this);
                _effects.RemoveAt(i);
                return;
            }
        }
    }

    public void RemoveEffectInstance(Effect effect)
    {
        if (_effects.Remove(effect)) effect.OnExpired(this);
    }

    public void ApplyEffect(CardEffect cardEffect)
    {
        foreach (Effect targetEffect in GetEffectPrioritize())
            targetEffect.OnAppliedOther(this, cardEffect, true);

        EffectType effectType = cardEffect.GetEffect().GetEffectType();
        int magnitude = cardEffect.GetMagnitude();
        if (Effect.Create(effectType, 0) is AttackEffect probe && probe.ConsumesDefense)
            magnitude = ConsumeDefense(magnitude);

        Effect effect = Effect.Create(effectType, magnitude);
        effect.OnApply(this);
    }
}
