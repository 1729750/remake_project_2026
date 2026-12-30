using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }
    private GameState _currentState;

    [SerializeField] private BattleManager battleManager;
    [SerializeField] private RewardManager rewardManager;
    [SerializeField] private MapManager mapManager;
    [SerializeField] private GameEndManager gameEndManager;
    [SerializeField] private FadeIn fadeIn;
    [SerializeField] private PlayerDeckPanel playerDeckPanel;
    [SerializeField] private CharacterData firstEnemyData;
    // "강한 적" 후보 풀(인스펙터 원본). Awake에서 _enemyCandidatePool로 복제되고, 이후로는 이 배열 자체를
    // 직접 건드리지 않는다. WeakBattleCount번째 전투부터 여기서 뽑는다.
    [SerializeField] private CharacterData[] enemyCandidates;
    // 실제로 뽑아가는 풀. ShowEnemySelection이 매번 이 중 3개를 중복 없이 랜덤으로 뽑아 보여주고,
    // 선택 여부와 무관하게 뽑힌 캐릭터는 여기서 제거되어 다시는 후보로 나오지 않는다.
    private List<CharacterData> _enemyCandidatePool;

    // "약한 적" 후보 풀 — 처음 WeakBattleCount번의 전투(ShowEnemySelection 호출 시점의
    // mapManager.GetCurrentRound() < WeakBattleCount)에서만 이 풀에서 뽑는다.
    [SerializeField] private CharacterData[] weakEnemyCandidates;
    private List<CharacterData> _weakEnemyCandidatePool;
    private const int WeakBattleCount = 2;
    // GenerateRandomEnemy가 만드는 3번째 후보(완전 무작위 덱)에 지정할 약한 AI.
    // 강한 라운드에는 대신 BattleManager.GetDefaultEnemyAI()를 쓴다.
    [SerializeField] private EnemyAIBehavior weakEnemyAI;

    // 일반 후보 풀과 별개인 보스 후보 목록. BossRound번째 승리 이후의 ShowEnemySelection부터는
    // 이 풀에서 하나만 뽑아 유일한 후보로 보여준다(스케일링 없이 디자이너가 만든 그대로).
    [SerializeField] private CharacterData[] bossCandidates;
    private const int BossRound = 4;
    // 지금 향하는 전투가 보스전인지. ShowEnemySelection에서 정해져 StartBattle 동안 유지되고,
    // BattleManager.NotifyDefeat가 승리 판정을 GameOver(패배)와 같은 화면으로 보낼지 정하는 데 쓰인다.
    public bool IsBossBattle { get; private set; }

    // 마지막으로 전투를 시작한 상대. 디버그 메뉴의 "전투 시작"이 같은 상대로 다시 싸울 때 쓴다.
    private CharacterData _lastEnemy;
    private bool _lastEnemyWasBoss;

    // MonoBehaviour가 아닌 순수 C# 클래스라 그냥 인스턴스를 들고 있는다.
    private readonly CharacterScaler characterScaler = new CharacterScaler();

    private const string EffectPricesResourcePath = "Data/EffectPrices";
    private static Dictionary<EffectType, EffectPriceInfo> _effectPriceCache;

    private const string EffectSummariesResourcePath = "Data/EffectSummaries";
    private static Dictionary<EffectType, string> _effectSummaryCache;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        _enemyCandidatePool = new List<CharacterData>(enemyCandidates);
        _weakEnemyCandidatePool = new List<CharacterData>(weakEnemyCandidates ?? Array.Empty<CharacterData>());

        BuildEffectPriceCache();
        BuildEffectSummaryCache();
    }

    // Resources/Data/EffectPrices.json을 읽어 EffectType별 가격/magnitude 범위표를 채운다.
    // JSON 예시(하한 10, 상한 20, 유닛 2 → 10/12/14/16/18/20 중 하나가 뽑힐 수 있다):
    // {
    //   "prices": [
    //     { "effectType": "Attack", "price": 1.5, "magnitudeMin": 1, "magnitudeMax": 5, "magnitudeUnit": 1 },
    //     { "effectType": "Strength", "price": 3, "magnitudeMin": 10, "magnitudeMax": 20, "magnitudeUnit": 2 }
    //   ]
    // }
    private static void BuildEffectPriceCache()
    {
        _effectPriceCache = new Dictionary<EffectType, EffectPriceInfo>();

        TextAsset json = Resources.Load<TextAsset>(EffectPricesResourcePath);
        if (json != null)
        {
            EffectPriceTable table = JsonUtility.FromJson<EffectPriceTable>(json.text);
            if (table?.prices != null)
            {
                foreach (EffectPriceJsonEntry entry in table.prices)
                {
                    if (Enum.TryParse(entry.effectType, true, out EffectType type))
                    {
                        _effectPriceCache[type] = new EffectPriceInfo
                        {
                            price = entry.price,
                            magnitudeMin = entry.magnitudeMin,
                            magnitudeMax = entry.magnitudeMax,
                            magnitudeUnit = entry.magnitudeUnit,
                        };
                    }
                    else
                    {
                        Debug.LogWarning($"[GameManager] EffectPrices.json에 알 수 없는 EffectType: {entry.effectType}");
                    }
                }
            }
        }
        else
        {
            Debug.LogWarning($"[GameManager] Resources/{EffectPricesResourcePath}.json을 찾지 못했습니다.");
        }
    }

    [Serializable]
    private class EffectPriceJsonEntry
    {
        public string effectType;
        public float price;
        public int magnitudeMin;
        public int magnitudeMax;
        public int magnitudeUnit;
    }

    [Serializable]
    private class EffectPriceTable
    {
        public List<EffectPriceJsonEntry> prices;
    }

    // Resources/Data/EffectSummaries.json을 읽어 EffectType별 설명 텍스트를 채운다.
    // JSON 예시:
    // {
    //   "summaries": [
    //     { "effectType": "Attack", "summary": "즉시 대상에게 피해를 입힌다." }
    //   ]
    // }
    private static void BuildEffectSummaryCache()
    {
        _effectSummaryCache = new Dictionary<EffectType, string>();

        TextAsset json = Resources.Load<TextAsset>(EffectSummariesResourcePath);
        if (json != null)
        {
            EffectSummaryTable table = JsonUtility.FromJson<EffectSummaryTable>(json.text);
            if (table?.summaries != null)
            {
                foreach (EffectSummaryJsonEntry entry in table.summaries)
                {
                    if (Enum.TryParse(entry.effectType, true, out EffectType type))
                    {
                        _effectSummaryCache[type] = entry.summary;
                    }
                    else
                    {
                        Debug.LogWarning($"[GameManager] EffectSummaries.json에 알 수 없는 EffectType: {entry.effectType}");
                    }
                }
            }
        }
        else
        {
            Debug.LogWarning($"[GameManager] Resources/{EffectSummariesResourcePath}.json을 찾지 못했습니다.");
        }
    }

    [Serializable]
    private class EffectSummaryJsonEntry
    {
        public string effectType;
        public string summary;
    }

    [Serializable]
    private class EffectSummaryTable
    {
        public List<EffectSummaryJsonEntry> summaries;
    }

    // TODO: MultiPlayMode 씬도 이 GameManager를 그대로 갖고 있어 여기서도 SingleMode 초기화가
    // 돌아간다. 싱글/멀티 구분은 아직 넣지 않았다(추후 추가 예정) — NetworkMatchBridge 쪽
    // 상태와 충돌하지 않는지 그 전까지는 주의해서 확인할 것.
    void Start()
    {
        _currentState = GameState.StartScreen;
        GameStart();
        fadeIn?.Play();

        // 튜토리얼로 들어왔으면 적 선택을 건너뛰고 전용 덱/적으로 바로 전투를 시작한다.
        if (TutorialSession.ConsumeRequest())
        {
            SetGameState(GameState.Battle);
            TutorialDirector.Launch(battleManager, TutorialSession.LoadSequence());
            return;
        }

        // 승리 후에는 BattleManager.NotifyDefeat가 Menu BGM을 다시 틀어주지만, 씬을 처음
        // 로드했을 때는 그 트리거가 없어 첫 전투 전까지 계속 무음이었다 — 여기서 시작해준다.
        SoundManager.Instance?.Play(BgmName.Menu);
        ShowEnemySelection();

        if (DebugMenu.Available)
            gameObject.AddComponent<DebugMenu>();
    }

    public void StartBattle(CharacterData enemyData)
    {
        _lastEnemy = enemyData;
        _lastEnemyWasBoss = IsBossBattle;
        SetGameState(GameState.Battle);
        PlayerInputManager.Instance.Unload();
        battleManager.StartBattle(PlayerManager.Instance.GetCharacterData(), enemyData);
    }


    public void EndBattle()
    {
        SetGameState(GameState.BattleEnd);
        PlayerInputManager.Instance.Unload();
        mapManager.AddTrophyForLastBattle();
        rewardManager.ShowRewardDisplay();
    }

    // BattleManager.NotifyDefeat가 플레이어 패배를 감지하면 호출한다. 지금은 상태 전환과
    // 결과 화면 표시만 하지만, 이후 게임오버 연출(카메라 효과/딜레이 등)이 추가될 수 있으므로
    // 그 자리를 마련해두기 위한 버퍼 함수다 — 호출부(BattleManager)는 바뀌지 않아도 된다.
    public void GameOver()
    {
        SetGameState(GameState.GameOver);
        PlayerInputManager.Instance.Unload();
        SoundManager.Instance?.Play(BgmName.GameLoseBGM);
        gameEndManager.ShowResult();
    }

    // BattleManager.NotifyDefeat가 보스전 승리를 감지하면 호출한다. GameOver와 화면 전환은
    // 완전히 동일하고(재시작/타이틀 버튼이 있는 같은 결과 화면), BGM만 다르다.
    public void GameWin()
    {
        SetGameState(GameState.GameOver);
        PlayerInputManager.Instance.Unload();
        SoundManager.Instance?.Play(BgmName.GameWinBGM);
        gameEndManager.ShowResult();
    }

    // 새 런을 시작하기 전 공통으로 거쳐야 하는, 씬에 현재 존재하는 SingleMode 매니저 전체 초기화.
    // Start()(씬이 처음 로드될 때)와, 이후 타이틀/게임오버 화면에서 새 런을 시작할 때 둘 다
    // 이 함수를 그대로 탄다.
    public void GameStart()
    {
        IsBossBattle = false;
        battleManager.Init();
        mapManager.Init();
        PlayerManager.Instance.Init();
        TransitionManager.Instance?.Init();
    }

    // ---------- 디버그 메뉴(DebugMenu) 전용 진입점 ----------
    // 지금 어떤 화면이든 남은 것을 정리한 뒤, 정상 플레이와 똑같은 전환 함수를 그대로 부른다.

    public void DebugSelectEnemy()
    {
        DebugAbortCurrentScreen();
        SetGameState(GameState.StartScreen);
        SoundManager.Instance?.Play(BgmName.Menu);
        ShowEnemySelection();
    }

    // 마지막으로 싸운 상대와 다시 전투를 시작한다. 이번 런에서 아직 상대를 고른 적이 없으면 아무것도 하지 않는다.
    public void DebugStartBattle()
    {
        if (_lastEnemy == null)
        {
            Debug.LogWarning("[DebugMenu] 아직 선택한 적이 없어 전투를 시작할 수 없습니다.");
            return;
        }

        DebugAbortCurrentScreen();
        SetGameState(GameState.StartScreen);
        // 그 사이 ShowEnemySelection이 다음 전투 기준으로 바꿔놨을 수 있어 그 상대의 값으로 되돌린다.
        IsBossBattle = _lastEnemyWasBoss;
        StartBattle(_lastEnemy);
    }

    // 보상 화면은 전투 화면 위에 얹히는 패널이라, 다른 셋과 달리 StartScreen을 거쳐 화면을 비우지 않고
    // 지금 화면 위에 그대로 띄운다. 전투 화면이 아닌 곳에서 부르면 그 화면이 뒤에 남는다(아직 처리하지 않음).
    public void DebugShowReward()
    {
        DebugAbortCurrentScreen();
        SoundManager.Instance?.Play(BgmName.Menu);
        EndBattle();
    }

    public void DebugGameWin()
    {
        DebugAbortCurrentScreen();
        SetGameState(GameState.StartScreen);
        GameWin();
    }

    public void DebugGameOver()
    {
        DebugAbortCurrentScreen();
        SetGameState(GameState.StartScreen);
        GameOver();
    }

    // 진행 중이던 전투/보상/덱 보기와 그 입력 context, BGM을 정리한다. 화면 on/off는 건드리지 않는다.
    private void DebugAbortCurrentScreen()
    {
        PlayerInputManager.Instance.UnloadAll();
        SoundManager.Instance?.StopBgm();
        battleManager.FinishBattle();
        rewardManager.ResetScreen();
        if (playerDeckPanel != null) playerDeckPanel.gameObject.SetActive(false);
    }

    // RewardManager가 카드 획득을 확정할 때 부르는, PlayerManager 덱을 직접 건드리는 지점.
    public void AddCard(CardDefinition card)
    {
        PlayerManager.Instance.AddCard(card);
    }

    // RewardManager가 카드 삭제를 확정할 때 부르는, PlayerManager 덱을 직접 건드리는 지점.
    public void DiscardCard(int index)
    {
        PlayerManager.Instance.DiscardCard(index);
    }

    // RewardManager가 카드 강화를 확정할 때 부르는, PlayerManager 덱을 직접 건드리는 지점.
    public void EnhanceCard(int index, CardUpgrade upgrade)
    {
        PlayerManager.Instance.GetDeck()[index].ApplyUpgrade(upgrade);
    }

    // EffectType당 강화 가격(강화 예산 산출용 계수). JSON의 price는 소숫점을 가질 수 있어 버림해서 반환한다.
    // 보통 Awake에서 이미 채워진 캐시를 그대로 읽지만, (에디터 툴 등에서) Awake보다 먼저 호출된 경우를
    // 대비해 비어 있으면 그때 채운다.
    public static int GetEffectPrice(EffectType effectType)
    {
        return Mathf.FloorToInt(GetEffectPriceInfo(effectType).price);
    }

    // EffectType당 magnitude 하한/상한/유닛 단위. RewardManager가 강화 후보의 magnitude를 고를 때 쓴다.
    public static EffectPriceInfo GetEffectPriceInfo(EffectType effectType)
    {
        if (_effectPriceCache == null)
            BuildEffectPriceCache();
        _effectPriceCache.TryGetValue(effectType, out EffectPriceInfo info);
        return info;
    }

    // effect 설명 텍스트. Resources/Data/EffectSummaries.json에서 읽어온 캐시를 반환한다
    // (PopupManager가 팝업 텍스트로 사용). 보통 Awake에서 이미 채워진 캐시를 그대로 읽지만,
    // (에디터 툴 등에서) Awake보다 먼저 호출된 경우를 대비해 비어 있으면 그때 채운다.
    public static string GetEffectSummary(EffectType effectType)
    {
        if (_effectSummaryCache == null)
            BuildEffectSummaryCache();
        _effectSummaryCache.TryGetValue(effectType, out string summary);
        return summary;
    }

    // 마지막 후보 슬롯은 _enemyCandidatePool에서 뽑지 않고 GenerateRandomEnemy로 완전히 새로
    // 생성한다. 나머지 (EnemySelectionCount - 1)개만 풀에서 뽑아 소모한다.
    private const int EnemySelectionCount = 3;

    public void ShowEnemySelection()
    {
        SetGameState(GameState.SelectEnemy);
        // 마우스 호버/클릭도 이 context가 맨 위일 때만 받도록 mapManager에 넘긴다.
        InputManager.InputContext selectionContext = PlayerInputManager.Instance.Load("Select", new Dictionary<string, Action>
        {
            ["Left"]     = () => mapManager.MoveSelection(-1),
            ["Right"]    = () => mapManager.MoveSelection(1),
            ["Up"]       = mapManager.LoadDeckDisplayInput,
            ["Select"]   = mapManager.ConfirmSelection,
            ["ViewDeck"] = () => playerDeckPanel?.Open(),
        });
        mapManager.SetSelectionInputContext(selectionContext);

        if (mapManager.GetCurrentRound() >= BossRound && bossCandidates != null && bossCandidates.Length > 0)
        {
            IsBossBattle = true;
            CharacterData bossSource = bossCandidates[UnityEngine.Random.Range(0, bossCandidates.Length)];
            CharacterData boss = characterScaler.ScaleBoss(bossSource, mapManager.GetCurrentRound());
            mapManager.ShowEnemySelection(new[] { boss });
            return;
        }

        IsBossBattle = false;

        bool isWeakRound = mapManager.GetCurrentRound() < WeakBattleCount;
        List<CharacterData> pool = isWeakRound ? _weakEnemyCandidatePool : _enemyCandidatePool;

        CharacterData[] picks = PickRandomDistinct(pool, EnemySelectionCount - 1);
        foreach (CharacterData pick in picks)
            pool.Remove(pick);

        CharacterData enemyA = picks.Length > 0 ? picks[0] : null;
        CharacterData enemyB = picks.Length > 1 ? picks[1] : null;
        CharacterData randomEnemy = GenerateRandomEnemy(mapManager.GetCurrentRound(), isWeakRound);

        // characterScaler가 셋 다 복사본으로 강화까지 마쳐서 돌려준다 — 원본(풀에서 뽑힌 에셋,
        // 방금 만든 randomEnemy)은 건드리지 않는다.
        CharacterData[] scaled = characterScaler.Scale(enemyA, enemyB, randomEnemy, mapManager.GetCurrentRound());
        CharacterData[] candidates = scaled.Where(c => c != null).ToArray();

        mapManager.ShowEnemySelection(candidates);
    }

    // 완전 무작위 적의 덱만 생성한다(강화는 CharacterScaler가 맡는다).
    // 1) RewardManager의 rewardCards 풀에서 8~12장을 중복 허용 랜덤으로 뽑아(각각 Clone) 덱을 구성한다.
    // 2) 80 ~ (120 + enemySelectionCount * 10) 사이의 체력을 골라 CharacterData로 감싼다.
    // enemySelectionCount: 지금까지 플레이어가 적을 선택(확정)한 횟수(MapManager.GetCurrentRound()).
    // isWeakRound: 약한 적 라운드(처음 WeakBattleCount번)면 weakEnemyAI를, 아니면
    // BattleManager.defaultEnemyAI를 이 무작위 적의 AI로 지정한다.
    private CharacterData GenerateRandomEnemy(int enemySelectionCount, bool isWeakRound)
    {
        CardDefinition[] rewardCards = rewardManager.GetRewardCards();
        if (rewardCards == null || rewardCards.Length == 0) return null;

        int cardCount = UnityEngine.Random.Range(8, 13); // 8~12
        List<CardDefinition> deck = new List<CardDefinition>(cardCount);
        for (int i = 0; i < cardCount; i++)
        {
            CardDefinition source = rewardCards[UnityEngine.Random.Range(0, rewardCards.Length)];
            deck.Add(source.Clone());
        }

        int maxHealth = UnityEngine.Random.Range(80, 121 + enemySelectionCount * 10);
        CardCollection collection = CardCollection.Create(deck);
        CharacterData randomEnemy = CharacterData.Create(maxHealth, collection);
        randomEnemy.SetEnemyAI(isWeakRound ? weakEnemyAI : battleManager.GetDefaultEnemyAI());
        return randomEnemy;
    }

    // source에서 최대 count개를 중복 없이 랜덤으로 뽑아 반환한다. source가 count보다 작으면 전부 반환한다.
    // 적 후보 풀(_enemyCandidatePool) 전용 — 카드 보상 쪽 랜덤 뽑기는 RewardManager가 자체적으로 갖는다.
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

    public GameState GetGameState()
    {
        return _currentState;
    }

    public void SetGameState(GameState newState)
    {
        GameState previousState = _currentState;
        _currentState = newState;

        // battleManager/mapManager/rewardManager의 activate/deactivate(및 그 사이 전환 연출)는
        // TransitionManager가 전담한다. 씬에 없다면(아직 배치 전이거나 테스트 환경) 기존처럼
        // 연출 없는 즉시 전환으로 대체한다.
        if (TransitionManager.Instance != null)
            TransitionManager.Instance.HandleStateChange(previousState, newState);
        else
            LoadAppropriateManager();
    }

    // TransitionManager가 없을 때의 대체 경로. 현재 gameState를 담당하는 manager만 enable하고
    // 나머지는 전부 disable한다(연출 없음).
    private void LoadAppropriateManager()
    {

        bool battleActive = false;
        bool mapActive = false;
        bool gameEndActive = false;
        switch (_currentState)
        {
            case GameState.StartScreen:
                break;
            case GameState.BattleEnd:
                battleActive = true;
                break;
            case  GameState.Battle:
                battleActive = true;
                break;
            case GameState.SelectEnemy:
                mapActive = true;
                break;
            case GameState.GameOver:
                gameEndActive = true;
                break;
            default:
                break;
        }

        battleManager.gameObject.SetActive(battleActive);
        mapManager.gameObject.SetActive(mapActive);
        gameEndManager.gameObject.SetActive(gameEndActive);

        // rewardPanel은 다른 오브젝트 위에 얹히는 패널이라 battleActive/mapActive와 상호배타적이지 않다.
        rewardManager.gameObject.SetActive(_currentState == GameState.BattleEnd);
    }

    // popupManager: 이 DeckDisplay가 뜨는 화면(호출부)의 팝업 인스턴스. 카드가 select됐을 때
    // 그 인스턴스로 효과 팝업을 띄우도록 그대로 전달한다(씬 전역 static Instance 대신).
    static public DeckDisplay SummonDeck(Func<CardDefinition, bool> filter = null, PopupManager popupManager = null)
    {
        DeckDisplay deckDisplay = Instantiate(Resources.Load<GameObject>("Prefabs/DeckDisplay")).GetComponent<DeckDisplay>();
        Camera cam = Camera.main;
        float screenHeight = 2f * cam.orthographicSize;
        float screenWidth = screenHeight * cam.aspect;
        deckDisplay.transform.position = new Vector3(cam.transform.position.x, cam.transform.position.y, deckDisplay.transform.position.z);
        deckDisplay.SetSize(new Vector2(screenWidth/3*2, screenHeight/3*2));
        deckDisplay.SetPopupManager(popupManager);
        deckDisplay.SetDeck(PlayerManager.Instance.GetDeck(), filter, 1.2f);
        return deckDisplay;
    }
}

public enum GameState{
    StartScreen,
    Battle,
    BattleEnd,
    SelectEnemy,
    GameOver,
}

// EffectPrices.json 한 항목이 담는 정보: 강화 예산 계수(price)와 magnitude를 고를 범위(min~max, unit 간격).
public struct EffectPriceInfo
{
    public float price;
    public int magnitudeMin;
    public int magnitudeMax;
    public int magnitudeUnit;
}