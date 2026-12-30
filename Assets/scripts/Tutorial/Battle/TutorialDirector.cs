using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// 튜토리얼 전투의 진행자. 본 게임과 같은 BattleManager로 전투를 돌리면서 단계마다
// "조건이 될 때까지 진행 → 전투 정지 + 하이라이트/안내 → 지정한 행동 → 재개"를 반복한다.
// 단계가 모두 끝나거나 다음 단계가 BattleWon이면(조작을 잠그지 않은 경우) 전투는 자유롭게 진행된다.
// 씬에 배치하지 않고 GameManager.Start가 Launch로 만든다.
public class TutorialDirector : MonoBehaviour
{
    public static TutorialDirector Instance { get; private set; }

    private const string InputMapName = "Tutorial";
    private const string ContinueAction = "Continue";
    private const string TitleSceneName = "BeforeGame";

    private enum Phase { Waiting, Showing, Free, Result }

    private BattleManager _battle;
    private TutorialSequence _sequence;
    private TutorialOverlay _overlay;
    private InputActionMap _map;
    private Camera _camera;

    private Phase _phase;
    private int _index;
    private float _showAt;
    private bool _won;
    // 안내를 클릭으로 넘긴 그 클릭이 같은 프레임에 카드까지 누르지 않게, 이 프레임까지는 행동을 막는다.
    private int _blockActionsUntilFrame = -1;
    // Step Editor가 진행 상황과 무관하게 띄워보는 단계. -1이면 미리보기 중이 아니다.
    private int _previewIndex = -1;

    public TutorialSequence Sequence => _sequence;
    public bool IsPreviewing => _previewIndex >= 0;

    // 지금 화면에 안내가 떠 있는 단계의 번호. 없으면 -1.
    public int DisplayedIndex
    {
        get
        {
            int index = IsPreviewing ? _previewIndex : _phase == Phase.Showing ? _index : -1;
            return _sequence != null && index < _sequence.steps.Count ? index : -1;
        }
    }

    public static void Launch(BattleManager battle, TutorialSequence sequence)
    {
        if (sequence == null || sequence.player == null || sequence.enemy == null)
        {
            Debug.LogError("[TutorialDirector] TutorialSequence가 없거나 player/enemy가 비어 있습니다.");
            return;
        }

        var director = new GameObject("TutorialDirector").AddComponent<TutorialDirector>();
        director._battle = battle;
        director._sequence = sequence;
        director.Begin();
    }

    private void Awake()
    {
        Instance = this;
        _camera = Camera.main;
        _overlay = TutorialOverlay.Create(transform);

        _map = new InputActionMap(InputMapName);
        InputAction action = _map.AddAction(ContinueAction, InputActionType.Button);
        action.AddBinding("<Keyboard>/space");
        action.AddBinding("<Keyboard>/enter");
        action.AddBinding("<Keyboard>/z");
        // 뗄 때 반응한다. 누를 때 넘기면 이어서 떼는 순간 그 자리의 카드가 클릭돼버린다.
        action.AddBinding("<Mouse>/leftButton").WithInteraction("press(behavior=1)");
        PlayerInputManager.Instance.LoadOverlay(_map,
            new Dictionary<string, Action> { [ContinueAction] = OnContinue });
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (PlayerInputManager.Instance != null)
            PlayerInputManager.Instance.UnloadOverlay(InputMapName);
        _map.Disable();
        _map.Dispose();
        Unhook();
    }

    private void Begin(int startIndex = 0)
    {
        Unhook();
        _battle.StartBattle(_sequence.player, _sequence.enemy, shuffleDecks: false);
        _battle.DefeatHandler = OnDefeat;
        _battle.GetPlayer().ActionFilter = IsActionAllowed;
        _battle.GetPlayer().ActionPerformed += OnActionPerformed;
        _won = false;
        WaitFor(startIndex);
    }

    private void Unhook()
    {
        if (_battle == null) return;
        _battle.DefeatHandler = null;
        CharacterManager player = _battle.GetPlayer();
        if (player == null) return;
        player.ActionFilter = null;
        player.ActionPerformed -= OnActionPerformed;
    }

    // ---------- 진행 ----------

    private void WaitFor(int index)
    {
        _index = index;
        if (_won && index >= _sequence.steps.Count)
        {
            Finish();
            return;
        }

        _phase = index < _sequence.steps.Count ? Phase.Waiting : Phase.Free;
        // 다음 단계 조건이 이미 충족됐으면 전투를 한 프레임도 흘리지 않고 바로 이어간다.
        if (!TryShow())
            _battle.SetPaused(false);
    }

    private void Finish()
    {
        if (string.IsNullOrEmpty(_sequence.winMessage))
        {
            ExitToTitle();
            return;
        }
        _phase = Phase.Result;
        _showAt = Time.time;
    }

    private void ExitToTitle()
    {
        PlayerInputManager.Instance.Unload();
        SceneManager.LoadScene(TitleSceneName);
    }

    private bool TryShow()
    {
        if (_phase != Phase.Waiting) return false;
        TutorialStep step = _sequence.steps[_index];
        if (!IsTriggered(step) || !CanPerform(step)) return false;

        _phase = Phase.Showing;
        _showAt = Time.time + step.showDelay;
        _battle.SetPaused(true);
        return true;
    }

    private void CompleteStep()
    {
        _blockActionsUntilFrame = Time.frameCount;
        WaitFor(_index + 1);
    }

    private void Update()
    {
        if (!IsPreviewing) TryShow();
    }

    private bool IsTriggered(TutorialStep step)
    {
        bool isVictory = _won && _battle.CurrentState == BattleState.BattleFinish;
        if (step.trigger == TutorialTrigger.BattleWon) return isVictory;
        if (step.trigger == TutorialTrigger.Immediately && isVictory) return true;
        if (_battle.CurrentState != BattleState.Turn) return false;

        switch (step.trigger)
        {
            case TutorialTrigger.TurnReached:        return _battle.GetCurrentTurn() + 1 >= step.turn;
            case TutorialTrigger.PlayerQueueHasCard: return HasCard(_battle.GetPlayer().GetQueue());
            case TutorialTrigger.PlayerQueueEmpty:   return !HasCard(_battle.GetPlayer().GetQueue());
            case TutorialTrigger.EnemyQueueHasCard:  return HasCard(_battle.GetEnemy().GetQueue());
            case TutorialTrigger.EnemyAttackImminent:
                return Array.Exists(_battle.GetEnemy().GetQueue(), card =>
                    card != null && card.GetCooldownLeft() <= 1
                    && card.GetEffects().Exists(effect => effect.IsAttackEffect()));
            default: return true;
        }
    }

    private static bool HasCard(CardInstance[] cards) => Array.Exists(cards, card => card != null);

    // 시킨 행동을 지금 할 수 없는데 멈춰버리면 영영 진행할 수 없다(코스트는 턴이 흘러야 찬다).
    // 그래서 할 수 있게 될 때까지는 조건이 맞아도 단계를 시작하지 않는다.
    private bool CanPerform(TutorialStep step)
    {
        CharacterManager player = _battle.GetPlayer();
        switch (step.requiredAction)
        {
            case TutorialAction.PlayCard:
                CardInstance card = player.GetHand()[step.actionSlot];
                return card != null && player.QueueHasFreeSlot() && card.GetCost() <= player.GetCost();
            case TutorialAction.Redraw:  return player.GetCost() > 0;
            case TutorialAction.Defense: return !player.GetIsGuard();
            default: return true;
        }
    }

    // ---------- 입력 ----------

    private bool IsReadyForInput => !IsPreviewing && Time.time >= _showAt;

    private bool IsActionAllowed(int action)
    {
        if (IsPreviewing || Time.frameCount <= _blockActionsUntilFrame) return false;
        switch (_phase)
        {
            case Phase.Free:    return true;
            case Phase.Waiting: return !_sequence.steps[_index].lockInputWhileWaiting;
            case Phase.Showing: return IsReadyForInput && Matches(_sequence.steps[_index], action);
            default:            return false;
        }
    }

    private static bool Matches(TutorialStep step, int action)
    {
        switch (step.requiredAction)
        {
            case TutorialAction.PlayCard: return action == step.actionSlot;
            case TutorialAction.Defense:  return action == CharacterManager.DefenseAction;
            case TutorialAction.Redraw:   return action == CharacterManager.RedrawAction;
            default:                      return false;
        }
    }

    private void OnActionPerformed(int action)
    {
        if (_phase == Phase.Showing && Matches(_sequence.steps[_index], action))
            CompleteStep();
    }

    private void OnContinue()
    {
        // 설정창 등 다른 화면이 위에 떠 있을 때의 입력은 무시한다.
        if (!IsReadyForInput || !_battle.GetPlayer().IsPointerInputActive()) return;

        if (_phase == Phase.Result)
        {
            if (_won)
            {
                ExitToTitle();
                return;
            }
            // 설명을 다 듣고 싸우다 졌으면 설명은 건너뛰고 전투만 다시 한다.
            PlayerInputManager.Instance.Unload();
            Begin(IsFreeBattle(_index) ? _index : 0);
        }
        else if (_phase == Phase.Showing && _sequence.steps[_index].requiredAction == TutorialAction.Continue)
        {
            CompleteStep();
        }
    }

    private void OnDefeat(CharacterManager loser)
    {
        _won = loser != _battle.GetPlayer();
        if (_won)
        {
            SoundManager.Instance?.Play(EffectSound.PlayerWin);
            // 승리 후 단계로 넘어간다. 그런 단계가 없으면 목록 끝으로 가서 바로 마무리한다.
            int next = _sequence.steps.FindIndex(_index < _sequence.steps.Count ? _index : 0,
                step => step.trigger == TutorialTrigger.BattleWon);
            WaitFor(next >= 0 && _index <= next ? next : _sequence.steps.Count);
            return;
        }

        _phase = Phase.Result;
        // 전투 막바지에 연타하던 입력으로 결과가 바로 넘어가지 않게 잠깐 기다린다.
        _showAt = Time.time + 0.5f;
    }

    private bool IsFreeBattle(int index) =>
        index >= _sequence.steps.Count || _sequence.steps[index].trigger == TutorialTrigger.BattleWon;

    // ---------- 표시 ----------

    // 카드 이동과 Step Editor의 값 변경이 바로 보이도록 매 프레임 다시 배치한다.
    private void LateUpdate()
    {
        int index = DisplayedIndex;
        if (index >= 0 && (IsPreviewing || Time.time >= _showAt))
        {
            TutorialStep step = _sequence.steps[index];
            Rect? highlight = step.target != TutorialTarget.None ? GetHighlightRect(step) : (Rect?)null;
            string hint = !string.IsNullOrEmpty(step.actionHint) ? step.actionHint
                : step.requiredAction == TutorialAction.Continue ? _sequence.continueHint : null;
            _overlay.Show(_sequence, GetViewRect(), highlight, GetMessageRect(step),
                FormatMessage(step.message), hint, step.icon, step.backdrop);
        }
        else if (!IsPreviewing && _phase == Phase.Result && Time.time >= _showAt)
        {
            Rect view = GetViewRect();
            var size = new Vector2(6f, 2f);
            _overlay.Show(_sequence, view, null, new Rect(view.center - size * 0.5f, size),
                _won ? _sequence.winMessage : _sequence.loseMessage, _sequence.continueHint);
        }
        else
        {
            _overlay.Hide();
        }
    }

    // 턴 길이는 밸런스 조정으로 바뀔 수 있어 문구에 숫자를 직접 적지 않고 실제 값을 채워 넣는다.
    private string FormatMessage(string message) =>
        message?.Replace("{turnDuration}", _battle.GetTurnDuration().ToString("0.##"));

    public Rect GetViewRect()
    {
        float height = _camera.orthographicSize * 2f;
        var size = new Vector2(height * _camera.aspect, height);
        return new Rect((Vector2)_camera.transform.position - size * 0.5f, size);
    }

    // 여백/보정을 더하기 전, 대상 자체의 사각형.
    public Rect GetTargetRect(TutorialStep step) =>
        TutorialTargetResolver.Resolve(step, _battle, GetViewRect().center);

    public Rect GetHighlightRect(TutorialStep step)
    {
        Rect target = GetTargetRect(step);
        Vector2 size = Vector2.Max(target.size + step.highlightPadding * 2f, Vector2.zero);
        return new Rect(target.center + step.highlightOffset - size * 0.5f, size);
    }

    public Vector2 GetMessageOrigin(TutorialStep step) =>
        step.messageFromScreenCenter ? GetViewRect().center : GetTargetRect(step).center;

    public Rect GetMessageRect(TutorialStep step) =>
        new Rect(GetMessageOrigin(step) + step.messageOffset - step.messageSize * 0.5f, step.messageSize);

    // ---------- Step Editor 전용 ----------

    // 전투를 멈추고 index번 단계의 배치만 띄운다. 전투 상황은 그 시점으로 바뀌지 않는다.
    public void Preview(int index)
    {
        _previewIndex = Mathf.Clamp(index, 0, Mathf.Max(_sequence.steps.Count - 1, 0));
        _battle.SetPaused(true);
    }

    // 미리보기를 끝내고 원래 진행하던 단계로 돌아간다.
    public void EndPreview()
    {
        if (!IsPreviewing) return;
        _previewIndex = -1;
        if (_phase == Phase.Waiting || _phase == Phase.Free)
            _battle.SetPaused(false);
    }

    public void Restart()
    {
        _previewIndex = -1;
        PlayerInputManager.Instance.Unload();
        Begin();
    }
}
