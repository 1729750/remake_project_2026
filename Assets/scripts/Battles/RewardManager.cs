using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// BattleManager 밖으로 분리된 보상 패널. 다른 오브젝트 위에 얹히는 패널이라 BattleManager와
// enable이 상호배타적일 필요는 없고, GameManager.LoadAppropriateManager가 GameState.BattleEnd
// 여부로 독립적으로 켜고 끈다.
//
// 카드 획득/삭제/강화 흐름(Select input context 관리 포함)을 전부 이 클래스가 갖고 있고,
// PlayerManager의 덱을 직접 건드려야 하는 지점(AddCard/DiscardCard/EnhanceCard)과
// ShowEnemySelection/SummonDeck처럼 RewardManager 바깥의 상태/자원을 다루는 지점만
// GameManager.Instance를 통해 호출한다.
//
// RewardDisplay(카드 획득/삭제/강화, 왼쪽부터 순서대로) 프리팹을 3번 instantiate해서
// transform의 직속 자식으로 붙이고 _rewardDisplays로 추적한다. 확정 즉시 3개 다 파괴한다
// (다음 보상 라운드에 다시 새로 instantiate). RewardDisplay는 이 첫 화면(보상 방식 선택)에만 쓰고,
// 그 다음 화면의 카드 획득 후보/강화 후보는 Card 프리팹(CardVisual)을 transform의 직속 자식으로
// 생성해 RewardDisplay와 같은 방식(ArrangeInRow)으로 늘어놓는다.
public class RewardManager : MonoBehaviour
{
    public static RewardManager Instance { get; private set; }

    private static readonly string[] RewardDisplayLabels = { "카드 획득", "카드 제거", "카드 강화" };

    [SerializeField] private Sprite[] rewardSprites;
    // 카드 획득 후보 풀. RewardCard()가 매번 이 중 3개를 중복 없이 랜덤으로 뽑아 보여준다.
    // GameManager.GenerateRandomEnemy도 GetRewardCards()로 이 풀을 그대로 가져다 쓴다.
    [SerializeField] private CardDefinition[] rewardCards;
    // 보상 화면(카드 획득/삭제/강화) 전용 팝업 인스턴스. 이 화면에서 만드는 CardVisual/DeckDisplay에
    // 전부 이 인스턴스를 넘긴다(씬 전역 static Instance 대신).
    [SerializeField] private PopupManager popupManager;

    public CardDefinition[] GetRewardCards() => rewardCards;

    private GameObject _rewardDisplayPrefab;
    private RewardDisplay[] _rewardDisplays;
    private int _rewardDisplaySelectedIndex;

    private const float CardScale = 4f;
    private GameObject _cardPrefab;
    private CardInstance[] _rewardCardInstances;
    private int _rewardCardSelectedIndex;

    // 강화 후보로 등장하면 안 되는 EffectType(실제 카드 효과가 아니라 내부 마킹용).
    // CharacterScaler.ScaleBoss도 "카드가 이미 가진 effect 중 강화 가능한 것"을 고를 때 이 목록을 그대로 쓴다.
    // CostToCooldown/CooldownToCost/DivideCooldown/TimeSkip/DefenseToCooldown는 싱글플레이에서는 더 이상
    // 쓰지 않지만(EffectType.cs 주석 참고 — 멀티플레이 쪽 공유 enum이라 값만 남겨둠) Effect.Create가
    // 이들을 전부 쓸모없는 기본 Effect로 떨어뜨리므로, 강화 후보로 뽑히면 아무 효과도 없는 "+0" 옵션이
    // 나온다 — 강화 풀에서 함께 제외한다.
    public static readonly EffectType[] EnhanceableEffectTypes = ((EffectType[])Enum.GetValues(typeof(EffectType)))
        .Where(type => type != EffectType.Disposable && type != EffectType.Preserve && type!=EffectType.Guard && type!=EffectType.Weak
            && type != EffectType.Poison
            && type != EffectType.CostToCooldown && type != EffectType.CooldownToCost
            && type != EffectType.DivideCooldown && type != EffectType.TimeSkip && type != EffectType.DefenseToCooldown)
        .ToArray();
    // cost:cooldown 분배가 1:2 경향을 띄도록, 예산 1당 이 확률로 cooldown 쪽에 배분한다.
    private const float CooldownAllocationChance = 2f / 3f;
    // Continuous 효과 강화 시 쿨다운 증가 상한. 지속형 카드는 쿨다운 = 효과 유지 기간이라 쿨다운 증가가
    // 대가(큐 슬롯 점유·재사용 지연)이자 이득(유지 기간 연장)이기도 하다 — 그래서 상한을 두고, 넘치는
    // 예산은 전부 코스트로 받는다. EffectPrices.json의 지속형 가격은 "코스트 + 쿨다운×0.5"가 예전(전부
    // 코스트로 받던 때)의 예산과 같아지도록 맞춰져 있다(쿨다운 1을 대가 0.5로 친다).
    private const int MaxContinuousCooldownIncrease = 2;
    // Instant/Continuous를 둘 다 지원하는 effectType이 강화 후보로 뽑혔을 때, 이 확률로 Continuous를
    // 고른다(나머지는 Instant). 한쪽만 지원하면 이 확률과 무관하게 그 하나로 고정된다.
    private const float ContinuousChance = 0.5f;
    // RollFeasibleEnhanceOption가 "덱의 카드 중 하나 이상에 대입 가능한 옵션"이 나올 때까지 다시
    // 굴리는 시도 횟수 상한. 덱이 비어 있는 등 정상적으로 불가능한 상황에서 무한 루프를 막는다.
    private const int MaxFeasibleRollAttempts = 100;

    private CardUpgrade[] _enhanceOptions;
    private CardVisual[] _enhanceVisuals;
    private int _enhanceSelectedIndex;

    // 카드 제거/강화 대상을 고르는 동안 떠 있는 DeckDisplay. 이 오브젝트의 자식이 아니라서 따로 들고 있는다.
    private DeckDisplay _deckDisplay;

    // 아래 3개 화면(보상 종류/카드 획득/강화 후보) 전부 WASD(Left/Right)로 선택을 옮길 때
    // MoveSelect1/2를 번갈아 재생한다 — 동시에 여러 화면이 열리지 않으므로 토글을 공유한다.
    private bool _moveSelectToggle;

    // 지금 이 매니저가 Load해 둔 Select context. 마우스 호버/클릭은 EventSystem이 바로 쏘기 때문에,
    // 키보드처럼 자연히 걸러지지 않는다 — 이 context가 맨 위일 때만 받아들인다.
    private InputManager.InputContext _inputContext;

    private void LoadSelectInput(Dictionary<string, Action> bindings)
    {
        _inputContext = PlayerInputManager.Instance.Load("Select", bindings);
    }

    private bool IsPointerInputActive() =>
        PlayerInputManager.Instance != null && PlayerInputManager.Instance.IsActive(_inputContext);

    // 보상 화면의 항목 하나에 마우스를 연결한다: 호버하면 키보드 Left/Right처럼 그 항목으로 선택이
    // 옮겨가고, 클릭하면 그 항목을 선택한 채 키보드 Select처럼 확정한다. 선택 상태는 전부 이 매니저의
    // select 함수(onHover)를 통해서만 바뀐다 — 뷰(RewardDisplay/CardVisual)는 이벤트만 알린다.
    // 항목 오브젝트는 확정 즉시 Destroy되므로 구독 해제는 따로 하지 않는다.
    private void BindPointer(GameObject root, SpriteRenderer area, int index, Action<int> onHover, Action onClick)
    {
        PointerTarget pointer = PointerTarget.Attach(root, area);
        pointer.Entered += _ =>
        {
            if (IsPointerInputActive()) onHover(index);
        };
        pointer.Clicked += _ =>
        {
            if (!IsPointerInputActive()) return;
            onHover(index);
            onClick();
        };
    }

    // 3개 화면(보상 종류/카드 획득/강화 후보) 공통 선택 이동. deselect(예전)→select(새) 딱 두 번만,
    // 이 순서로 불러야 한다 — 팝업을 띄우는 SetSelected가 select될 때마다 곧장 Show를 부르므로, 전체를
    // 훑으며 i==selectedIndex로 매번 다시 세팅하면(예전 방식) 방금 selected로 켠 것 뒤에 다른 항목의
    // deselect 호출이 뒤이어 실행되며 Show(null)로 덮어써버렸다.
    private void ChangeSelection(ref int selectedIndex, int newIndex, Action<int, bool> setSelected)
    {
        if (newIndex == selectedIndex) return;
        setSelected(selectedIndex, false);
        selectedIndex = newIndex;
        setSelected(selectedIndex, true);
        PlayMoveSelectSound();
    }

    private static int Wrap(int index, int count) => (index % count + count) % count;

    private void PlayMoveSelectSound()
    {
        SoundManager.Instance?.Play(_moveSelectToggle ? EffectSound.MoveSelect1 : EffectSound.MoveSelect2);
        _moveSelectToggle = !_moveSelectToggle;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    // 카드 획득/삭제/강화 중 무엇을 할지 고르는 첫 화면. RewardDisplay를 3개 instantiate해서
    // transform의 직속 자식으로 붙이고, 그 커서(HighLight)를 나타낼 수 있도록 좌우로 나란히 늘어놓는다.
    public void ShowRewardDisplay()
    {
        _rewardDisplays = CreateRewardDisplayRow(RewardDisplayLabels);
        if (_rewardDisplays == null) return;

        _rewardDisplaySelectedIndex = 0;
        _rewardDisplays[_rewardDisplaySelectedIndex].SetSelected(true);
        for (int i = 0; i < _rewardDisplays.Length; i++)
            BindPointer(_rewardDisplays[i].gameObject, _rewardDisplays[i].GetPointerArea(), i,
                SelectRewardDisplay, ConfirmRewardSelection);

        LoadSelectInput(new Dictionary<string, Action>
        {
            ["Left"]   = () => MoveRewardDisplaySelection(-1),
            ["Right"]  = () => MoveRewardDisplaySelection(1),
            ["Select"] = ConfirmRewardSelection,
        });
    }

    // RewardDisplay 프리팹을 labels.Length개 instantiate해서 transform의 직속 자식으로 좌우로 나란히 늘어놓는다.
    private RewardDisplay[] CreateRewardDisplayRow(string[] labels)
    {
        if (_rewardDisplayPrefab == null)
            _rewardDisplayPrefab = Resources.Load<GameObject>("Prefabs/RewardDisplay");
        if (_rewardDisplayPrefab == null) return null;

        RewardDisplay[] displays = new RewardDisplay[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            displays[i] = Instantiate(_rewardDisplayPrefab, transform).GetComponent<RewardDisplay>();
            displays[i].Init(labels[i], rewardSprites[i]);
        }

        ArrangeInRow(displays, displays[0].GetPointerArea().bounds.size.x);
        return displays;
    }

    // items를 가운데 정렬로 좌우로 나란히 늘어놓는다. 간격은 항목 하나 너비(itemWidth)의 2배.
    // null인 항목은 자리만 비워 둔다.
    private static void ArrangeInRow(IReadOnlyList<Component> items, float itemWidth)
    {
        float spacing = itemWidth * 2f;
        for (int i = 0; i < items.Count; i++)
            if (items[i] != null)
                items[i].transform.localPosition = new Vector3((i - (items.Count - 1) / 2f) * spacing, 0f, 0f);
    }

    // Card 프리팹을 보상 화면용(앞면, UI 레이어)으로 transform의 직속 자식에 instantiate한다.
    // 내용(CardInstance.SetVisual 또는 CardVisual.SetUpgrade)은 호출부가 채운다.
    private CardVisual SpawnCardVisual()
    {
        if (_cardPrefab == null)
            _cardPrefab = Resources.Load<GameObject>("Prefabs/Card");
        if (_cardPrefab == null) return null;

        CardVisual visual = Instantiate(_cardPrefab, transform).GetComponent<CardVisual>();
        visual.SetPopupManager(popupManager);
        visual.SetFace(true);
        visual.SetLayer("UI");
        visual.transform.localScale = Vector3.one * CardScale;
        return visual;
    }

    private void MoveRewardDisplaySelection(int delta)
    {
        if (_rewardDisplays == null || _rewardDisplays.Length == 0) return;
        SelectRewardDisplay(Wrap(_rewardDisplaySelectedIndex + delta, _rewardDisplays.Length));
    }

    private void SelectRewardDisplay(int index)
    {
        if (_rewardDisplays == null || index < 0 || index >= _rewardDisplays.Length) return;
        ChangeSelection(ref _rewardDisplaySelectedIndex, index, (i, selected) => _rewardDisplays[i].SetSelected(selected));
    }

    // 왼쪽부터 순서대로 카드 획득/삭제/강화에 대응한다.
    private void ConfirmRewardSelection()
    {
        switch (_rewardDisplaySelectedIndex)
        {
            case 0: RewardCard(); break;
            case 1: RewardCardDelete(); break;
            case 2: RewardCardEnhance(); break;
        }
    }

    // 확정되면 instantiate해뒀던 RewardDisplay 3개를 전부 파괴한다.
    private void ClearRewardDisplay()
    {
        if (_rewardDisplays != null)
            foreach (RewardDisplay display in _rewardDisplays)
                if (display != null) Destroy(display.gameObject);
        _rewardDisplays = null;
    }

    // RewardDisplay 왼쪽 패널: 카드 획득.
    private void RewardCard()
    {
        PlayerInputManager.Instance.Unload();
        ClearRewardDisplay();
        LoadSelectInput(new Dictionary<string, Action>
        {
            ["Left"]   = () => MoveRewardCardSelection(-1),
            ["Right"]  = () => MoveRewardCardSelection(1),
            ["Select"] = ApplyRewardCardSelection,
        });
        ShowRewardCard(PickRandomDistinct(rewardCards, 3));
    }

    private void ApplyRewardCardSelection()
    {
        CardDefinition selected = ConfirmRewardCard();
        if (selected != null)
            GameManager.Instance.AddCard(selected);

        ConfirmReward();
    }

    // RewardDisplay 가운데 패널: 화면 크기 DeckDisplay를 띄워 버릴 카드를 고른다.
    private void RewardCardDelete()
    {
        PlayerInputManager.Instance.Unload();
        ClearRewardDisplay();

        DeckDisplay deckDisplay = GameManager.SummonDeck(null, popupManager);
        _deckDisplay = deckDisplay;

        LoadSelectInput(new Dictionary<string, Action>
        {
            ["Left"]   = () => deckDisplay.MoveSelectionHorizontal(-1),
            ["Right"]  = () => deckDisplay.MoveSelectionHorizontal(1),
            ["Up"]     = () => deckDisplay.MoveSelectionVertical(-1),
            ["Down"]   = () => deckDisplay.MoveSelectionVertical(1),
            ["Select"] = () =>
            {
                GameManager.Instance.DiscardCard(deckDisplay.GetSelectedIndex());
                Destroy(deckDisplay.gameObject);
                ConfirmReward();
            },
        });
        deckDisplay.SelectFirst();
    }

    // RewardDisplay 오른쪽 패널: 카드 강화. 강화 후보(EffectType/정수 값/EffectTarget) 3개를
    // 랜덤으로 뽑아 보여주고 고르게 한다.
    private void RewardCardEnhance()
    {
        PlayerInputManager.Instance.Unload();
        ClearRewardDisplay();

        List<CardDefinition> deck = PlayerManager.Instance.GetDeck();
        CardUpgrade[] options = new CardUpgrade[3];
        for (int i = 0; i < options.Length; i++)
            options[i] = RollFeasibleEnhanceOption(deck);

        SelectEnhance(options);
        LoadSelectInput(new Dictionary<string, Action>
        {
            ["Left"]   = () => MoveEnhanceSelection(-1),
            ["Right"]  = () => MoveEnhanceSelection(1),
            ["Select"] = ShowEnhanceDeckSelection,
        });
    }

    // 강화 후보 하나 = 카드 effect(Disposable/Preserve 제외) + 그 가격(GameManager.GetEffectPrice)에
    // magnitude를 곱한 예산을 cost/cooldown 감소량으로 랜덤 분배한 CardUpgrade.
    // effectType을 정한 뒤 GameManager로부터 magnitude 범위(min/max/unit)를 받아 그 안에서 magnitude를
    // 고르고, 그 magnitude로 price(예산)를 계산하는 순서를 따른다.
    // GameManager.GenerateRandomEnemy도 이 메서드로 강화 옵션을 뽑으므로 public.
    public static CardUpgrade RollEnhanceOption()
    {
        EffectType effectType = EnhanceableEffectTypes[UnityEngine.Random.Range(0, EnhanceableEffectTypes.Length)];
        return RollEnhanceOption(effectType);
    }

    // effectType을 고정한 채(무작위로 고르지 않고) magnitude/target/카테고리/cost·cooldown delta만 새로 굴린다.
    // CharacterScaler.ScaleBoss처럼 강화할 effectType을 먼저 정해야 하는 호출부가 쓴다.
    public static CardUpgrade RollEnhanceOption(EffectType effectType)
    {
        EffectPriceInfo priceInfo = GameManager.GetEffectPriceInfo(effectType);
        int magnitude = RollMagnitude(priceInfo);

        Effect effect = Effect.Create(effectType, magnitude);
        EffectTarget target = ResolveEnhanceTarget(effect.TargetPolarity, magnitude);
        CardEffect cardEffect = new CardEffect(effect, target);

        // Instant/Continuous 둘 다 되는 타입은 80/20으로 하나를 고르고, 한쪽만 되는 타입은 그걸로
        // 고정한다 — CardEffect에 명시적으로 남겨둬야 CanEnhance/CardDefinition.AddEffect가 어느
        // cardType 카드에 붙을 수 있는지 판단할 수 있다.
        EffectCategory appliedCategory = RollAppliedCategory(effect.SupportedCategories);
        cardEffect.SetAppliedCategory(appliedCategory);

        int priceMagnitude = effect.DoesntUseMagnitude ? 1 : magnitude;
        int budget = Mathf.RoundToInt(priceInfo.price * Mathf.Abs(priceMagnitude));

        // Instant(공격 등)는 쿨다운 증가가 시전 시간이 길어져 상대가 반응하기 쉬워지는 실제 대가이므로
        // 코스트/쿨다운에 제한 없이 나눠 받는다. Continuous는 쿨다운 증가가 유지 기간 연장(이득)이기도
        // 해서 MaxContinuousCooldownIncrease까지만 쿨다운으로 받고 나머지는 코스트로 받는다.
        int maxCooldownUnits = appliedCategory == EffectCategory.Continuous ? MaxContinuousCooldownIncrease : int.MaxValue;
        (int costUnits, int cooldownUnits) = DistributeBudget(budget, maxCooldownUnits);
        return new CardUpgrade(cardEffect, costUnits, cooldownUnits);
    }

    // supported가 둘 다 켜져 있으면 ContinuousChance 확률로 Continuous, 아니면 Instant. 하나만
    // 지원하면(단일 비트) 그 값 그대로 고정해서 돌려준다.
    private static EffectCategory RollAppliedCategory(EffectCategory supported)
    {
        if (supported == (EffectCategory.Instant | EffectCategory.Continuous))
            return UnityEngine.Random.value < ContinuousChance ? EffectCategory.Continuous : EffectCategory.Instant;
        return supported;
    }

    // 덱의 카드 중 하나 이상에 CanEnhance를 통과하는 옵션이 나올 때까지 RollEnhanceOption()을 다시
    // 굴린다 — Continuous 옵션은 Continuous 카드에만, Instant 옵션은 Instant 카드에만 붙을 수
    // 있으므로, 지금 덱 구성상 애초에 어디에도 못 붙는 옵션을 플레이어에게 보여주지
    // 않기 위함이다. 시도 횟수는 MaxFeasibleRollAttempts로 상한을 둔다(덱이 비정상적인 극단적
    // 상황에서도 무한 루프에 빠지지 않도록 하는 방어용 — 마지막 시도 결과를 그냥 반환한다).
    private static CardUpgrade RollFeasibleEnhanceOption(List<CardDefinition> deck)
    {
        CardUpgrade option = RollEnhanceOption();
        for (int attempt = 1; attempt < MaxFeasibleRollAttempts && !deck.Any(def => CanEnhance(def, option)); attempt++)
            option = RollEnhanceOption();
        return option;
    }

    // source에서 최대 count개를 중복 없이 랜덤으로 뽑아 반환한다. source가 count보다 작으면 전부 반환한다.
    // 뽑고 난 뒤 source 자체는 건드리지 않는다(같은 카드가 다음 보상 라운드에 다시 나올 수 있다).
    private static T[] PickRandomDistinct<T>(IReadOnlyList<T> source, int count)
    {
        if (source == null || source.Count == 0) return Array.Empty<T>();

        List<T> pool = new List<T>(source);
        int pickCount = Mathf.Min(count, pool.Count);
        T[] result = new T[pickCount];
        for (int i = 0; i < pickCount; i++)
        {
            int index = UnityEngine.Random.Range(0, pool.Count);
            result[i] = pool[index];
            pool.RemoveAt(index);
        }
        return result;
    }

    // magnitudeMin~magnitudeMax 사이를 magnitudeUnit 간격으로 나눈 값 중 하나를 랜덤으로 고른다.
    // 예: min 10, max 20, unit 2 → 10/12/14/16/18/20 중 하나.
    private static int RollMagnitude(EffectPriceInfo info)
    {
        int unit = Mathf.Max(1, info.magnitudeUnit);
        int min = info.magnitudeMin;
        int max = Mathf.Max(min, info.magnitudeMax);

        int steps = (max - min) / unit + 1;
        return min + unit * UnityEngine.Random.Range(0, steps);
    }

    // budget을 1씩 나눠 각각 베르누이 시행으로 cost/cooldown에 배분한다.
    // CooldownAllocationChance(2/3)로 cooldown 쪽에 더 자주 배분되어 cost:cooldown이 대략 1:2가 된다.
    // budget은 price(음수 가능)와 magnitude(magnitudeMin이 음수면 음수 가능)의 곱이라 음수로 들어올 수
    // 있다. 음수면 for문이 그냥 0번 돌아 아무 일도 없는 것처럼 되어버리므로, isNegative 플래그로 부호만
    // 정규화(양수로 뒤집기)한 뒤 기존 루프를 그대로 재사용한다 — 즉 |budget| 단위로 같은 방향(cost/cooldown
    // 감소)만큼 배분된다.
    // maxCooldownUnits: cooldown 쪽으로 배분될 수 있는 최대치(넘치는 몫은 cost로 간다).
    private static (int costUnits, int cooldownUnits) DistributeBudget(int budget, int maxCooldownUnits)
    {
        bool isNegative = budget < 0;
        if (isNegative) budget = -budget;

        int costUnits = 0;
        int cooldownUnits = 0;
        for (int i = 0; i < budget; i++)
        {
            if (cooldownUnits < maxCooldownUnits && UnityEngine.Random.value < CooldownAllocationChance)
                cooldownUnits++;
            else
                costUnits++;
        }
        return (costUnits, cooldownUnits);
    }

    private static EffectTarget ResolveEnhanceTarget(EffectTargetPolarity polarity, int magnitude)
    {
        bool positiveMagnitude = magnitude > 0;
        switch (polarity)
        {
            case EffectTargetPolarity.Positive: return positiveMagnitude ? EffectTarget.User : EffectTarget.Opponent;
            case EffectTargetPolarity.Negative: return positiveMagnitude ? EffectTarget.Opponent : EffectTarget.User;
            default:                            return UnityEngine.Random.value < 0.5f ? EffectTarget.User : EffectTarget.Opponent;
        }
    }

    // option을 def에 강화로 적용해도 되는지: effect가 3개 미만이면 항상 가능(새 슬롯에 추가),
    // 3개 이상이면 같은 EffectType+같은 appliedCategory인 기존 효과가 있어 병합(AddMagnitude)될
    // 때만 가능하다(CardDefinition.UpgradeEffect가 실제로 병합하는 기준과 반드시 일치해야 한다).
    // 단, magnitude를 안 쓰는 효과(Disposable/Preserve/DivideCooldown류)는 이미 가진 카드에 또
    // 얹어봐야 의미가 없으므로 병합 대상이 있으면 아예 제외한다.
    // 그리고 CardDefinition.AddEffect/TryReconcileCardType과 동일하게, option의 appliedCategory와
    // def의 cardType이 서로 맞아야 한다(Continuous는 Continuous 카드에만, Instant는 Instant 카드에만)
    // — 안 맞으면 애초에 AddEffect가 거부할 옵션이므로 여기서 미리 걸러낸다.
    // Continuous는 Instant와 달리 같은 타입끼리 magnitude를 합쳐 중첩할 수 없다 — 이미 같은 타입의
    // continuous 효과가 있으면 슬롯 여유와 무관하게 그 카드엔 아예 적용할 수 없다.
    // ShowEnhanceDeckSelection(DeckDisplay 필터)과 GameManager.GenerateRandomEnemy(무작위 적 생성)가
    // 전부 이 판정을 공유하므로 public.
    public static bool CanEnhance(CardDefinition def, CardUpgrade option)
    {
        // 강화 결과 코스트가 15(CharacterManager.MaxCost)를 넘기면 그 카드엔 적용할 수 없다 — 플레이어가
        // 영원히 못 낼 카드를 만들어버리는 강화를 막는다. RollFeasibleEnhanceOption(어떤 카드에도 못 붙는
        // 옵션이면 리롤)과 ShowEnhanceDeckSelection(DeckDisplay 필터)이 전부 이 메서드를 통해 걸러진다.
        if (def.GetCost() + option.costDelta > CharacterManager.MaxCost)
            return false;

        EffectCategory appliedCategory = option.effect.GetAppliedCategory();
        CardType requiredCardType = appliedCategory == EffectCategory.Continuous ? CardType.Continuous : CardType.Instant;
        if (def.GetCardType() != requiredCardType)
            return false;

        EffectType upgradeType = option.effect.GetEffect().GetEffectType();

        if (appliedCategory == EffectCategory.Continuous && def.GetEffects().Any(effect =>
                effect.GetEffect().GetEffectType() == upgradeType && effect.GetAppliedCategory() == EffectCategory.Continuous))
            return false;

        bool hasMergeTarget = def.GetEffects().Any(effect =>
            effect.GetEffect().GetEffectType() == upgradeType && effect.GetAppliedCategory() == appliedCategory);

        if (option.effect.GetEffect().DoesntUseMagnitude && hasMergeTarget)
            return false;

        if (def.GetEffects().Length < 3)
            return true;

        return hasMergeTarget;
    }

    // 강화 후보 선택 확정: DeckDisplay를 띄워 강화할 카드를 고르게 한다.
    private void ShowEnhanceDeckSelection()
    {
        CardUpgrade option = ConfirmEnhanceSelection();
        PlayerInputManager.Instance.Unload();

        DeckDisplay deckDisplay = GameManager.SummonDeck(def => CanEnhance(def, option), popupManager);
        _deckDisplay = deckDisplay;
        LoadSelectInput(new Dictionary<string, Action>
        {
            ["Left"]   = () => deckDisplay.MoveSelectionHorizontal(-1),
            ["Right"]  = () => deckDisplay.MoveSelectionHorizontal(1),
            ["Up"]     = () => deckDisplay.MoveSelectionVertical(-1),
            ["Down"]   = () => deckDisplay.MoveSelectionVertical(1),
            ["Select"] = () =>
            {
                GameManager.Instance.EnhanceCard(deckDisplay.GetSelectedIndex(), option);
                Destroy(deckDisplay.gameObject);
                ConfirmReward();
            },
        });
        deckDisplay.SelectFirst();
    }

    // RewardDisplay 오른쪽 패널(카드 강화)에서 뽑아둔 강화 후보 3개를 Card 프리팹으로 보여준다.
    // 표시 내용(효과, cost/cooldown 증감량)은 CardVisual.SetUpgrade가 채운다.
    private void SelectEnhance(CardUpgrade[] options)
    {
        _enhanceOptions = options;
        _enhanceSelectedIndex = 0;

        CardVisual[] visuals = new CardVisual[options.Length];
        for (int i = 0; i < options.Length; i++)
        {
            visuals[i] = SpawnCardVisual();
            if (visuals[i] == null) return;
            visuals[i].SetUpgrade(options[i]);
        }
        _enhanceVisuals = visuals;
        ArrangeInRow(visuals, visuals[0].GetBackgroundSize().x);

        visuals[_enhanceSelectedIndex].SetSelected(true);
        for (int i = 0; i < visuals.Length; i++)
            BindPointer(visuals[i].gameObject, visuals[i].GetBackgroundRenderer(), i,
                SelectEnhanceOption, ShowEnhanceDeckSelection);
    }

    private void MoveEnhanceSelection(int delta)
    {
        if (_enhanceVisuals == null || _enhanceVisuals.Length == 0) return;
        SelectEnhanceOption(Wrap(_enhanceSelectedIndex + delta, _enhanceVisuals.Length));
    }

    private void SelectEnhanceOption(int index)
    {
        if (_enhanceVisuals == null || index < 0 || index >= _enhanceVisuals.Length) return;
        ChangeSelection(ref _enhanceSelectedIndex, index, (i, selected) => _enhanceVisuals[i].SetSelected(selected));
    }

    // 강화 후보 선택을 확정하고, 표시해뒀던 카드 3개를 정리한다.
    private CardUpgrade ConfirmEnhanceSelection()
    {
        CardUpgrade selected = _enhanceOptions[_enhanceSelectedIndex];

        ClearEnhanceOptions();

        return selected;
    }

    private void ClearEnhanceOptions()
    {
        if (_enhanceVisuals != null)
            foreach (CardVisual visual in _enhanceVisuals)
                if (visual != null) Destroy(visual.gameObject);
        _enhanceVisuals = null;
        _enhanceOptions = null;
    }

    // 보상을 확정하지 않고 화면을 중단할 때(디버그 메뉴) 어느 단계에 있었든 남은 오브젝트를 전부 치운다.
    // 입력 context는 건드리지 않는다 — 호출부(GameManager)가 stack 전체를 비운다.
    public void ResetScreen()
    {
        ClearRewardDisplay();
        ClearRewardCard();
        ClearEnhanceOptions();
        if (_deckDisplay != null) Destroy(_deckDisplay.gameObject);
        _deckDisplay = null;
        if (popupManager != null) popupManager.Hide();
    }

    // rewardCards에 맞는 카드 오브젝트를 만들어 transform의 직속 자식으로 그대로 넣는다.
    private void ShowRewardCard(CardDefinition[] cardOptions)
    {
        ClearRewardCard();

        _rewardCardInstances = new CardInstance[cardOptions.Length];
        CardVisual[] visuals = new CardVisual[cardOptions.Length];
        for (int i = 0; i < cardOptions.Length; i++)
        {
            if (cardOptions[i] == null) continue;

            visuals[i] = SpawnCardVisual();
            if (visuals[i] == null) continue;

            // 아직 소유자가 없는 카드라 owner 없이 표시 전용 CardInstance로 감싼다
            _rewardCardInstances[i] = new CardInstance(cardOptions[i], null);
            _rewardCardInstances[i].SetVisual(visuals[i]);
        }

        CardVisual firstVisual = visuals.FirstOrDefault(visual => visual != null);
        if (firstVisual == null) return;
        ArrangeInRow(visuals, firstVisual.GetBackgroundSize().x);

        _rewardCardSelectedIndex = 0;
        _rewardCardInstances[_rewardCardSelectedIndex]?.SetSelected(true);
        for (int i = 0; i < _rewardCardInstances.Length; i++)
        {
            CardVisual visual = _rewardCardInstances[i]?.GetVisual();
            if (visual == null) continue;
            BindPointer(visual.gameObject, visual.GetBackgroundRenderer(), i,
                SelectRewardCard, ApplyRewardCardSelection);
        }
    }

    private void MoveRewardCardSelection(int delta)
    {
        if (_rewardCardInstances == null || _rewardCardInstances.Length == 0) return;
        SelectRewardCard(Wrap(_rewardCardSelectedIndex + delta, _rewardCardInstances.Length));
    }

    private void SelectRewardCard(int index)
    {
        if (_rewardCardInstances == null || index < 0 || index >= _rewardCardInstances.Length) return;
        ChangeSelection(ref _rewardCardSelectedIndex, index, (i, selected) => _rewardCardInstances[i]?.SetSelected(selected));
    }

    private CardDefinition ConfirmRewardCard()
    {
        if (_rewardCardInstances == null || _rewardCardInstances.Length == 0) return null;

        return _rewardCardInstances[_rewardCardSelectedIndex]?.GetDefinition();
    }

    // ShowRewardCard가 다시 불릴 때(다음 보상 라운드) 이전에 만들어둔 카드들을 정리한다.
    private void ClearRewardCard()
    {
        if (_rewardCardInstances == null) return;
        foreach (CardInstance instance in _rewardCardInstances)
            if (instance != null && instance.GetVisual() != null) Destroy(instance.GetVisual().gameObject);
        _rewardCardInstances = null;
    }

    // 보상 화면(카드 획득/삭제/강화 중 무엇이든)을 완전히 닫는 공통 지점.
    // reward 쪽에서 마지막으로 남아있던 input context를 여기서 pop한다.
    // ClearRewardCard는 원래 ShowRewardCard 시작 시점에만 불려서, "카드 획득"을 confirm한 뒤에는
    // 카드 오브젝트 3장이 계속 RewardPanel 밑에 남아있었다(다음에 다시 "카드 획득"을 고를 때만
    // 지워짐) — delete/enhance로 확정해도 마찬가지였다. 여기서 공통으로 정리해 어떤 경로로
    // confirm하든 남지 않게 한다.
    private void ConfirmReward()
    {
        ClearRewardCard();
        PlayerInputManager.Instance.Unload();
        GameManager.Instance.ShowEnemySelection();
    }
}
