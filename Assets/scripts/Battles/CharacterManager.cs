using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

public class CharacterManager: MonoBehaviour
{
    // SelectCard의 특수 행동 인덱스 (카드 선택과 상호배타 — 턴 종료 시 하나만 실행된다)
    public const int RedrawAction = -2;
    public const int DefenseAction = -1;
    private int _maxHealth = 100;
    private int _specialAction; // 0 = 없음, RedrawAction/DefenseAction
    private List<CardInstance> _deck;
    
    private int _health;
    private int _cost;
    public const int MaxCost = 15;
    private List<Effect> _effects;
    // 큐의 Defend 카드와 별개로 존재하는 "추가" 방어도 풀(예: LastStandEffect가 맞을 때마다 쌓아줌).
    // GetDefense()에 합산되고, ConsumeDefense가 큐의 Defend를 다 쓴 뒤 마지막으로 여기서 소모한다.
    private int _bonusDefense;
    [SerializeField] private CardDefinition[] startDeck;
    [SerializeField] private GameObject queueRoots;
    [SerializeField] private bool isHandVisualized;
    [SerializeField] private GameObject handsRoot;
    // BattleManager가 양쪽 CharacterManager에 공통으로 물려주는 전투 화면 팝업(HandManager가 씀).
    [SerializeField] private PopupManager handPopupManager;
    [SerializeField] private Transform hpBar;
    [SerializeField] private TextMeshPro hpText;
    [SerializeField] private bool shrinkRight = true;
    [SerializeField] private bool playerControlled = true;
    // playerControlled가 false일 때만 쓰인다. CharacterInit에서 enemyData(CharacterData)의
    // EnemyAIBehavior, 없으면 BattleManager.defaultEnemyAI로 채워진다.
    private EnemyAIBehavior enemyAI;
    [SerializeField] private TextMeshPro costText;
    [SerializeField] private RectTransform effectList;
    [SerializeField] private TextMeshPro defenseText;
    [SerializeField] private GameObject defenseIndicator;
    [SerializeField] private Transform[] defenseIndicatorRestPosition;
    [SerializeField] private float defenseIndicatorMoveDuration = 0.3f;
    private readonly List<EffectDisplay> _effectDisplays = new List<EffectDisplay>();
    private HandManager _handManager;
    private QueueManager _queueManager;
    private GameObjectPool _cardPool;
    private Coroutine _defenseIndicatorCoroutine;
    // CharacterInit에서 load한 전투 입력 context. 손패 카드 클릭은 이 context가 맨 위일 때만 받는다
    // (설정 패널 등 다른 화면이 위에 떠 있으면 키보드 PlayCard1..4처럼 같이 막힌다).
    private InputManager.InputContext _battleInputContext;

    private bool _isGuard = false;
    public bool GetIsGuard() => _isGuard;
    
    private int tickSpeed=1;

    // 튜토리얼이 "지금 이 행동만 허용"을 걸 때 쓴다. 지정돼 있으면 SelectCard는 이 함수가 true를 돌려준
    // 인덱스(0~3, RedrawAction, DefenseAction)만 처리한다. 키보드/마우스 모두 SelectCard를 거친다.
    public Func<int, bool> ActionFilter { get; set; }
    // SelectCard로 행동이 실제로 이루어졌을 때(예약만 된 경우 제외) 그 인덱스를 알린다.
    public event Action<int> ActionPerformed;

    private bool _shuffleDeck = true;

    public void ChangeTickSpeed(int delta)
    {
        tickSpeed += delta;
        // 틱 속도가 바뀌면 이번 턴 종료에 발동할 공격 카드도 달라진다.
        _queueManager?.RefreshMotions(tickSpeed);
    }
    public void CharacterInit(CardDefinition[] deck, int maxHealth, EnemyAIBehavior enemyAI = null, bool shuffleDeck = true)
    {
        _shuffleDeck = shuffleDeck;
        _maxHealth=maxHealth;
        startDeck = deck;
        _isGuard = false;
        tickSpeed=1;
        this.enemyAI = enemyAI;
        // 이전 전투 화면이 발동 연출(QueueManager.StrikeCardVisual) 도중에 꺼졌다면 그 카드가 풀에 반납되지
        // 못하고 남아 있을 수 있으므로, 손패/큐를 비운 뒤 풀 전체를 회수한다.
        ClearHandAndQueue();
        _cardPool.ReleaseAll();
        Clear();

        //덱 생성
        if (startDeck != null)
            foreach (var def in startDeck)
                _deck.Add(new CardInstance(def,this));
        
        //덱 셔플
        ShuffleDeck();

        //손 채우기
        _handManager.FillHand();
        
        //(만약 플레이어라면) 조작키 할당
        if (playerControlled)
        {
            
            _battleInputContext = PlayerInputManager.Instance.Load("Battle", new Dictionary<string, Action>
            {
                ["PlayCard1"] = () => SelectCard(0),
                ["PlayCard2"] = () => SelectCard(1),
                ["PlayCard3"] = () => SelectCard(2),
                ["PlayCard4"] = () => SelectCard(3),
                ["ReDraw"]    = () => SelectCard(CharacterManager.RedrawAction),
                ["Defense"]   = () => SelectCard(CharacterManager.DefenseAction),
            });
        }
    }

    private void ShuffleDeck()
    {
        if (!_shuffleDeck) return;
        for (int i = _deck.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (_deck[i], _deck[j]) = (_deck[j], _deck[i]);
        }
    }
    
    private void Update()
    {
        UpdateCostDisplay();
        if (!playerControlled)
            UpdateAi();
    }

    public void OnTurnStart()
    {
        if (_handManager == null) return;
        for (int i = _effects.Count - 1; i >= 0; i--)
            _effects[i].OnTurnStarted(this);
        int healEnergyAmount = 2;
        if (_isGuard) healEnergyAmount--;
        if (_cost >= 10) healEnergyAmount--;
        EnergyHeal(healEnergyAmount);
        UpdateEffectList();
        // 방어도는 큐에 있는 카드들의 방어 효과 magnitude 합으로 매 턴 시작마다 다시 계산해 표시한다.
        UpdateDefenseDisplay();
        // healEnergy/effect 처리가 끝난 직후, 지난 턴에 코스트/큐가 부족해 select된 채로 남아있던
        // 카드가 있으면 강제로 재시도한다 — 여전히 안 되면 HandManager.UseCard가 자연히 실패하고
        // select 상태만 남는다.
        _handManager.UseCard();
        _handManager.FillHand();
        PlayUpcomingAttackSoundIfNeeded();
        // 이번 턴 시작 로직이 전부 끝난 뒤(코스트 회복 등 반영 완료 시점) preview cost/cooldown을
        // 다시 계산해, 지금 코스트로 낼 수 없는 손패 카드에 Unplayable 오버레이를 켠다.
        _handManager.RefreshHandDisplay();
    }

    // 상대 큐에 이번 턴 종료 시 발동될(cooldownLeft가 1 이하인) Attack 효과 카드가 있으면 경고음을 재생한다.
    // 전투가 이미 끝난 상태(BattleFinish)라면 재생하지 않는다 — OnTurnStart는 보통 그 전에 걸러지지만,
    // BattleManager.Instance나 CurrentState를 통해 한 번 더 방어적으로 확인한다.
    private void PlayUpcomingAttackSoundIfNeeded()
    {
        if (!playerControlled) return;
        if (SoundManager.Instance == null || BattleManager.Instance == null) return;
        if (BattleManager.Instance.CurrentState == BattleState.BattleFinish) return;

        CharacterManager opponent = BattleManager.Instance.GetOpponent(this);
        if (opponent == null) return;

        foreach (CardInstance queued in opponent.GetQueue())
        {
            if (queued == null || queued.GetCooldownLeft() > 1) continue;

            foreach (CardEffect cardEffect in queued.GetEffects())
            {
                if (cardEffect.IsAttackEffect())
                {
                    SoundManager.Instance.Play(EffectSound.UpcomingAttack);
                    return;
                }
            }
        }
    }

    // 턴 종료 처리는 BattleManager.ResolveTurnEnd가 양쪽을 단계별로 번갈아 부른다(순서는 그쪽 참고).
    // 한쪽의 처리를 통째로 먼저 끝내면, 같은 턴 종료에 끝나는 방어 카드가 먼저 처리되는 쪽만
    // 상대 공격을 못 막는 비대칭이 생긴다.
    public void TickQueue() => _queueManager.TickCooldowns(tickSpeed);

    public void ResolveReadyCards(bool continuousCards) => _queueManager.ResolveReadyCards(this, continuousCards);

    // 화상/독 같은 턴 종료 효과. 이번 턴 종료에 큐를 떠나는 스킬 카드의 효과도 아직 살아 있을 때 부른다.
    public void TickTurnEndEffects()
    {
        // 화상/독 틱이 TakeDamage → OnDamaged로 다른 효과(Overcharge 등)를 지울 수 있어 인덱스 순회는
        // 같은 효과를 두 번 부르거나 건너뛸 수 있다 — 스냅샷을 순회하고, 이미 제거된 것은 건너뛴다.
        foreach (Effect effect in _effects.ToArray())
            if (_effects.Contains(effect))
                effect.OnTurnEnded(this);
    }

    public void OnTurnEnd()
    {
        // 플레이어는 select된 카드가 있어도 여기서 건드리지 않는다 — 다음 OnTurnStart의
        // 재시도로 넘긴다. AI는 이제 Update()가 턴 내내 매 프레임 판단해서 곧장 사용하므로
        // (UpdateAi 참고) 턴 종료 시점에 따로 뽑아 쓸 필요가 없다.
        _specialAction = 0;
        // 매 턴 종료마다 손패 카드들의 비용/효과 표시를 이번 턴에 바뀐 버프 상태에 맞게 다시 계산한다.
        _handManager.RefreshHandDisplay();
        _queueManager.RefreshMotions(tickSpeed);
    }

    // ReDraw: 손패 전부를 덱에 되돌리고 셔플 후 다시 채운다
    private bool Redraw()
    {
        if (_cost == 0) return false;
        _cost--;
        _handManager.ReturnHandToDeck();
        ShuffleDeck();
        _handManager.FillHand();
        Debug.Log($"[{gameObject.name}] Redrew hand");
        return true;
    }

    // defenseIndicator: Defense 액션이 선택되면 defenseIndicatorRestPosition[1]로,
    // 아니면(다른 선택/턴 종료) [0]으로 Lerp를 이용해 부드럽게 이동한 뒤, [0]에 도달하면 비활성화된다.
    private void SetDefenseIndicatorActive(bool active)
    {
        if (defenseIndicator == null || defenseIndicatorRestPosition == null) return;

        int targetIndex = active ? 1 : 0;
        if (targetIndex >= defenseIndicatorRestPosition.Length || defenseIndicatorRestPosition[targetIndex] == null) return;

        if (!active && !defenseIndicator.activeSelf) return;

        if (_defenseIndicatorCoroutine != null)
            StopCoroutine(_defenseIndicatorCoroutine);

        if (active)
            defenseIndicator.SetActive(true);

        _defenseIndicatorCoroutine = StartCoroutine(MoveDefenseIndicator(defenseIndicatorRestPosition[targetIndex].position, !active));
    }

    private IEnumerator MoveDefenseIndicator(Vector3 targetPosition, bool deactivateOnComplete)
    {
        Transform indicatorTransform = defenseIndicator.transform;
        Vector3 startPosition = indicatorTransform.position;
        float elapsed = 0f;

        while (elapsed < defenseIndicatorMoveDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / defenseIndicatorMoveDuration));
            indicatorTransform.position = Vector3.Lerp(startPosition, targetPosition, t);
            yield return null;
        }

        indicatorTransform.position = targetPosition;
        if (deactivateOnComplete)
            defenseIndicator.SetActive(false);
        _defenseIndicatorCoroutine = null;
    }

    // 마우스(손패 카드 클릭)를 받아들일지: 플레이어 쪽이고, 전투 입력 context가 맨 위일 때만.
    // 적 손패 클릭이나 설정 패널 등이 위에 떠 있을 때의 클릭은 여기서 걸러진다.
    public bool IsPointerInputActive() =>
        playerControlled && PlayerInputManager.Instance != null && PlayerInputManager.Instance.IsActive(_battleInputContext);

    public void SelectCard(int index)
    {
        if (BattleManager.Instance == null || BattleManager.Instance.CurrentState != BattleState.Turn) return;
        if (ActionFilter != null && !ActionFilter(index)) return;
        if (index == RedrawAction || index == DefenseAction)
        {
            _specialAction = index;
            _handManager.UnselectCard();
            Debug.Log($"[{gameObject.name}] Selected action: {(index == RedrawAction ? "ReDraw" : "Defense")}");
            bool performed = true;
            if (index == RedrawAction)
            {
                performed = Redraw();
            }
            else if (index == DefenseAction)
            {
                _isGuard = !_isGuard;
            }
            SetDefenseIndicatorActive(_isGuard);
            if (performed) ActionPerformed?.Invoke(index);
            return;
        }

        _isGuard = false;
        var hand = _handManager.GetHand();
        if (index < 0 || index >= hand.Length || hand[index] == null) return;
        _specialAction = 0;
        SetDefenseIndicatorActive(false);

        string cardName = hand[index].GetDefinition().name;
        if (_handManager.UseCardImmediately(index))
        {
            // 지금 바로 낼 수 있었으면(코스트/큐 여유 있음) select를 거치지 않고 곧장 사용된다.
            Debug.Log($"[{gameObject.name}] Used card: {cardName}");
            ActionPerformed?.Invoke(index);
        }
        else
        {
            // 지금은 낼 수 없으면(QueueCard가 실패) select만 해두고, 다음 OnTurnStart 재시도로 넘긴다.
            _handManager.SelectCard(index);
            Debug.Log($"[{gameObject.name}] Selected card: {cardName}");
        }
    }

    // AI(!playerControlled) 전용 판단. 매 Update마다(턴 중일 때만) enemyAI에게 현재 전투 상황
    // 스냅샷을 넘겨 행동(0~3: 손패 카드 인덱스, 4: 방어, 5: 아무것도 안 함)을 물어보고 그대로 적용한다.
    // 상대가 턴 도중에 카드를 새로 내면(예: 공격을 큐에 올리면) 그 다음 프레임부터 바로 반영해서 반응한다.
    private void UpdateAi()
    {
        if (BattleManager.Instance == null || BattleManager.Instance.CurrentState != BattleState.Turn) return;
        if (enemyAI == null || BattleManager.Instance.IsPaused) return;

        BattleSnapshot snapshot = BattleManager.Instance.BuildSnapshot(this);
        ApplyAiAction(enemyAI.Decide(snapshot));
    }

    // select를 거치지 않고 바로 UseCardImmediately를 쓰는 이유: enemyAI가 고르는 카드는 이미
    // "지금 코스트로 낼 수 있는지" preview까지 확인한 뒤라 실패할 일이 거의 없고, select/unselect
    // 사운드가 매 프레임 반복 재생되는 것도 피할 수 있다.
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
                SetDefenseIndicatorActive(false);
                string cardName = hand[action].GetDefinition().name;
                if (_handManager.UseCardImmediately(action))
                    Debug.Log($"[{gameObject.name}] AI used card: {cardName}");
                break;
            }

            case EnemyAIBehavior.ActionDefend:
                if (!_isGuard)
                {
                    _isGuard = true;
                    SetDefenseIndicatorActive(true);
                    Debug.Log($"[{gameObject.name}] AI is guarding");
                }
                break;

            case EnemyAIBehavior.ActionStopDefend:
                if (_isGuard)
                {
                    _isGuard = false;
                    SetDefenseIndicatorActive(false);
                }
                break;

            case EnemyAIBehavior.ActionNone:
            default:
                break;
        }
    }

    // 전투 종료 시(BattleManager.NotifyDefeat) 손패/큐를 덱으로 되돌리지 않고 그대로 비운다
    // (다음 전투는 CharacterInit이 덱 자체를 새로 만들기 때문에 되돌릴 필요가 없다).
    public void ClearHandAndQueue()
    {
        _handManager?.ClearHand();
        _queueManager?.ClearQueue();
    }

    public int getmaxHealth() => _maxHealth;
    public int GetHealth() => _health;

    // 방어도 = 자신의 큐에 있는 카드들 중 방어 효과가 아직 남긴(소모되지 않은) magnitude의 합
    // (DefendEffect(Continuous) 참고) + _bonusDefense(LastStandEffect 등이 큐 카드와 무관하게 쌓아준 몫).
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

    // LastStandEffect처럼 큐의 Defend 카드와 무관하게 방어도를 더해주는(또는 자신이 준 만큼 회수하는)
    // 효과가 쓴다. 0 밑으로는 내려가지 않는다.
    public void AddBonusDefense(int amount)
    {
        _bonusDefense = Mathf.Max(0, _bonusDefense + amount);
        UpdateDefenseDisplay();
    }

    public int GetCost() => _cost;
    public Effect[] GetEffects() => _effects.ToArray();
    public Effect[] GetEffectPrioritize() => _effects.OrderByDescending(e => e.GetEffectPriority()).ToArray();

    public void Init()
    {
        _effects = new List<Effect>();
        _deck = new List<CardInstance>();

        // 손패/큐를 오가는 카드 시각 오브젝트(Card 프리팹)를 위한 풀의 부모. 카드가 손패/큐에 없는
        // 동안(덱에 있는 동안) 비활성 상태로 여기에 파킹된다 — TurnTimerOverlay와 같은 방식으로
        // 씬 참조 없이 직접 만든다. 여기서 한 번만 풀을 만들고 CharacterInit(매 전투)에서는 반납만
        // 하므로 전투가 반복돼도 Instantiate/Destroy가 쌓이지 않는다.
        if (_cardPool == null)
        {
            Transform deckRoot = new GameObject("Deck").transform;
            deckRoot.SetParent(transform);
            _cardPool = new GameObjectPool(Resources.Load<GameObject>("Prefabs/Card"), deckRoot);
        }

        _queueManager = new QueueManager(queueRoots, _cardPool, GetHpAnchor());
        _handManager = new HandManager(this, handsRoot, isHandVisualized, handPopupManager, _cardPool);

        Clear();
    }

    // CharacterInit(전투 시작마다 호출되어 같은 CharacterManager를 재사용)에서도 불리므로,
    // 데이터(_effects/_health/_cost, 방어도는 큐가 비워지면서 자연히 0이 된다)뿐 아니라 그걸 반영하는 시각 요소(HP바, 방어도 표시,
    // effectList 아이콘, defenseIndicator)까지 전부 이전 전투의 흔적 없이 리셋해야 한다.
    public void Clear()
    {
        _effects.Clear();
        _deck = new List<CardInstance>();
        _health = _maxHealth;
        _cost = 0;
        _bonusDefense = 0;
        UpdateHPBar();
        UpdateDefenseDisplay();
        UpdateEffectList();
        ResetDefenseIndicator();
    }

    // defenseIndicator를 비활성 상태로, rest position[0]으로 되돌린다. 진행 중이던 이동 코루틴이
    // 있으면 중단한다(순간 리셋이라 Lerp로 움직일 필요가 없다).
    private void ResetDefenseIndicator()
    {
        if (defenseIndicator == null || defenseIndicatorRestPosition == null
            || defenseIndicatorRestPosition.Length == 0 || defenseIndicatorRestPosition[0] == null)
            return;

        if (_defenseIndicatorCoroutine != null)
        {
            StopCoroutine(_defenseIndicatorCoroutine);
            _defenseIndicatorCoroutine = null;
        }

        defenseIndicator.transform.position = defenseIndicatorRestPosition[0].position;
        defenseIndicator.SetActive(false);
    }

    private void UpdateHPBar()
    {
        if (hpText != null)
            hpText.text = $"{Mathf.Max(_health, 0)}/{_maxHealth}";

        if (hpBar == null) return;
        float ratio = (float)_health / _maxHealth;
        if (ratio < 0f) ratio = 0f;
        float offset = shrinkRight ? (ratio - 1f) * 0.5f : (1f - ratio) * 0.5f;
        hpBar.localScale = new Vector3(ratio, 1f, 1f);
        hpBar.localPosition = new Vector3(offset, 0f, 0f);
    }

    // 실제로 들어간 피해량(guard 반감 반영 후)을 돌려준다 — AttackEffect.OnApply가 이 값으로
    // OnDamaging(공격 쪽 "내가 때렸다" 훅)을 트리거할지 판단한다.
    public int Attacked(int damage)
    {
        if (_isGuard) damage /= 2;
        PlayDamageSound(damage);
        TakeDamage(damage);
        return Mathf.Max(damage, 0);
    }

    // isGuard면 Weak/Damage/Big 대신 DamageGuarded를 재생한다. 방어도 상쇄 여부는 이 시점에는 이미
    // 반영이 끝난 뒤라(ApplyEffect의 ConsumeDefense가 Attacked 호출 전에 처리) 여기서는
    // 다루지 않는다 — DamageShielded는 ConsumeDefense가 직접 재생한다.
    private void PlayDamageSound(int damage)
    {
        if (SoundManager.Instance == null) return;

        if (_isGuard)
        {
            SoundManager.Instance.Play(EffectSound.DamageGuarded);
        }
        else if (damage <= 10)
        {
            SoundManager.Instance.Play(EffectSound.DamageWeak);
        }
        else if (damage <= 30)
        {
            SoundManager.Instance.Play(EffectSound.Damage);
        }
        else
        {
            SoundManager.Instance.Play(EffectSound.DamageBig);
        }
    }

    // amount는 이미 방어도 상쇄가 끝난 뒤의 순수 체력 피해다(ApplyEffect.ConsumeDefense 참고).
    public void TakeDamage(int amount)
    {
        if (amount <= 0)
            return;
        _health -= amount;
        UpdateHPBar();
        Debug.Log($"[{gameObject.name}] Took {amount} damage (HP: {_health})");
        // "나는 맞았다" 이벤트 — continuous(skill) 효과가 반응할 기회(예: 맞으면 사라지는 버프,
        // 맞을 때마다 방어도를 얻는 효과). OnApply 등으로 이 턴에 새로 걸린 효과까지 다 반영된
        // 뒤 호출되도록, 목록 복사본(GetEffectPrioritize)을 순회한다.
        foreach (Effect effect in GetEffectPrioritize())
            effect.OnDamaged(this, amount);
        if (_health <= 0 && BattleManager.Instance != null)
        {
            Debug.Log($"[{gameObject.name}] Defeated!");
            BattleManager.Instance.NotifyDefeat(this);
        }
    }

    public void Heal(int amount)
    {
        _health += amount;
        UpdateHPBar();
    }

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
        UpdateCostDisplay();
    }
    
    // 들어오는 공격 magnitude를 자신의 큐에 있는 방어 카드들로, 그 다음 _bonusDefense로 순서대로
    // 상쇄한다(방어 magnitude 1당 공격 magnitude 1). 각 카드는 자기 자신의 남은 magnitude에서만
    // 소모되므로, 이미 다 쓴 카드가 나중에 큐를 떠나며 새로 얻은 다른 카드의 방어도를 대신 앗아가는
    // 일이 없다. 남은(상쇄 못한) 공격 magnitude를 반환한다.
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

        if (consumedTotal > 0)
        {
            SoundManager.Instance?.Play(EffectSound.DamageShielded);
            UpdateDefenseDisplay();
        }
        return incomingDamage;
    }

    public void PlayCard(CardInstance card)
    {
        card.Play(this);
        // Play() 안에서 ExitQueue가 카드의 남은(소모되지 않은) 방어 magnitude를 큐에서 제거할 수
        // 있으므로(공격 한 번 못 맞고 쿨타임이 다 된 방어 카드), 여기서도 다시 반영해준다.
        UpdateDefenseDisplay();

        List<CardEffect> cardEffects = card.GetEffects();
        foreach (CardEffect cardEffect in cardEffects)
        {
            if (cardEffect.GetEffect().GetEffectType() == EffectType.Disposable)
                return;
        }

        ReturnToDeck(card);
        return;
    }

    // 카드 하나를 실제로 큐에 편입시키는 유일한 통로. 코스트가 모자라거나 큐가 꽉 차 있으면 실패하고
    // 카드는 손패에 그대로 남는다(호출부인 HandManager가 처리). 성공하면 그 즉시 스킬(Continuous)
    // 효과가 부여되고(EnterQueue) 코스트를 차감한다.
    public bool QueueCard(CardInstance card, GameObject cardObject)
    {
        if (_cost < card.GetCost() || !_queueManager.HasFreeSlot()) return false;
        if (!_queueManager.AddCard(card, cardObject)) return false;

        card.Use();
        card.EnterQueue(this);
        _queueManager.RefreshMotions(tickSpeed);

        _cost -= card.GetCost();
        UpdateCostDisplay();
        UpdateDefenseDisplay();
        return true;
    }

    // 화면 요소의 위치를 읽기 위한 접근자(튜토리얼 하이라이트용). 카드 오브젝트는 풀에서 재사용되므로
    // 받은 쪽은 저장해두지 말고 매번 슬롯 번호로 다시 조회해야 한다.
    public Transform GetHpAnchor() => hpBar != null ? hpBar.parent : null;
    public Transform GetCostAnchor() => costText != null ? costText.transform.parent : null;
    public Transform GetDefenseAnchor() => defenseText != null ? defenseText.transform.parent : null;
    public Transform GetEffectListAnchor() => effectList;
    public GameObject GetHandCardObject(int index) => _handManager?.GetCardObject(index);
    public Transform GetHandSlot(int index) => _handManager?.GetSlot(index);
    public GameObject GetQueueCardObject(int index) => _queueManager?.GetCardObject(index);
    public Transform GetQueueSlot(int index) => _queueManager?.GetSlot(index);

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

    public void ReturnToDeck(CardInstance card)
    {
        _deck.Add(card);
    }

    public void InsertIntoDeckRandomly(CardInstance card)
    {
        _deck.Insert(UnityEngine.Random.Range(0, _deck.Count + 1), card);
    }

    // 덱(아직 뽑히지 않은 카드들)에 있을 때만 제거한다. 이미 손패/큐로 나간 카드는 건드리지 않는다.
    public bool RemoveFromDeck(CardInstance card) => _deck.Remove(card);

    public void AddEffect(Effect effect)
    {
        _effects.Add(effect);
    }

    public void RemoveEffect<T>() where T : Effect
    {
        for (int i = 0; i < _effects.Count; i++)
        {
            if (_effects[i] is T)
            {
                Debug.Log($"[{gameObject.name}] Lost effect: {_effects[i].GetEffectType()}");
                _effects[i].OnExpired(this);
                _effects.RemoveAt(i);
                return;
            }
        }
    }

    // RemoveEffect<T>와 달리 정확히 이 인스턴스를 제거한다. Effect.OnExitQueue처럼 타입만으로는
    // 어느 스택인지 구분할 수 없는(제네릭 타입 인자가 없는) 런타임 경로에서 쓴다.
    public void RemoveEffectInstance(Effect effect)
    {
        if (_effects.Remove(effect))
        {
            Debug.Log($"[{gameObject.name}] Lost effect: {effect.GetEffectType()}");
            effect.OnExpired(this);
        }
    }

    public void ApplyEffect(CardEffect cardEffect)
    {
        Debug.Log($"applying {cardEffect.GetEffect().GetEffectType()} effect");

        // Priority 내림차순으로 OnAppliedOther를 호출한다(OnApplyingOther가 GetEffectPrioritize를
        // 쓰는 것과 동일한 규칙). Guard(Priority 99)가 가장 먼저 배율을 반영하고, 방어 소모
        // (DefendEffect, Priority -1)는 이 정렬된 순회가 전부 끝난 뒤에 실행되어 항상 마지막이 된다.
        Effect[] targetEffects = GetEffectPrioritize();
        foreach (Effect targetEffect in targetEffects)
            targetEffect.OnAppliedOther(this, cardEffect, true);

        EffectType effectType = cardEffect.GetEffect().GetEffectType();
        int magnitude = cardEffect.GetMagnitude();

        // 공격 계열(ConsumesDefense인 것만 — 방어를 무시하는 공격 변종은 제외)은 자신의 큐에
        // 있는 방어 카드들을 순회해 상쇄한다(DefendEffect 참고) — 위 OnAppliedOther 정렬 순회 이후이므로
        // Guard 등 배율 계열 효과가 이미 반영된 값을 상쇄한다.
        if (Effect.Create(effectType, 0) is AttackEffect probe && probe.ConsumesDefense)
            magnitude = ConsumeDefense(magnitude);

        Effect effect = Effect.Create(effectType, magnitude);
        effect.OnApply(this);
    }

    private void UpdateCostDisplay()
    {
        if (costText == null) return;
        costText.text = $"{_cost}/{MaxCost}";
    }

    private void UpdateDefenseDisplay()
    {
        if (defenseText == null) return;
        int defense = GetDefense();
        bool show = defense >= 1;
        defenseText.transform.parent.gameObject.SetActive(show);
        defenseText.text = defense.ToString();
    }

    // effectList 영역의 높이에 맞춰 effectDisplay(아이콘+수치)를 인스턴스화하고,
    // shrinkRight가 false면 왼쪽부터, true면 오른쪽부터 순서대로 채워나간다.
    private void UpdateEffectList()
    {
        if (effectList == null) return;

        foreach (EffectDisplay display in _effectDisplays)
            Destroy(display.gameObject);
        _effectDisplays.Clear();

        float containerHeight = effectList.sizeDelta.y;
        float edge = (shrinkRight ? 1f : -1f) * effectList.sizeDelta.x / 2f;
        float direction = shrinkRight ? -1f : 1f;
        float cursor = edge;

        foreach (var effect in _effects)
        {
            if (effect == null) continue;

            EffectDisplay display = EffectDisplay.Spawn(effectList);
            if (display == null) return;
            _effectDisplays.Add(display);

            display.SetEffect(effect, effect.GetMagnitude().ToString());

            Vector2 spriteSize = display.GetSpriteSize();
            float nativeHeight = spriteSize.y > 0f ? spriteSize.y : containerHeight;
            float scale = nativeHeight > 0f ? containerHeight / nativeHeight : 1f;
            display.SetScale(scale);

            float displayWidth = (spriteSize.x > 0f ? spriteSize.x : containerHeight) * scale;
            float centerX = shrinkRight ? cursor - displayWidth / 2f : cursor + displayWidth / 2f;
            display.SetLocalPosition(new Vector3(centerX, 0f, 0f));

            cursor += direction * displayWidth;
        }
    }
}
