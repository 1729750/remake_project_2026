// Assets/scripts/Battles/BattleManager.cs의 헤드리스 사본. 턴 진행 순서(ResolveTurnEnd)는 원본과 동일하고,
// 실시간 턴(turnDuration초)은 고정 프레임(fps)으로 쪼개 양쪽 AI의 Decide를 매 프레임 부른다.
using UnityEngine;

public enum BattleState { BattleStarting, TurnStart, Turn, TurnEnd, BattleFinish }

public class BattleManager
{
    public static BattleManager Instance { get; private set; }

    private readonly CharacterManager _a;
    private readonly CharacterManager _b;
    private readonly float _turnDuration;
    private readonly int _fps;
    private int _turn;
    private float _remaining;

    public BattleState CurrentState { get; private set; }
    public CharacterManager Loser { get; private set; }
    public int Turns => _turn;

    public BattleManager(CharacterManager a, CharacterManager b, float turnDuration = 1.5f, int fps = 30)
    {
        _a = a; _b = b; _turnDuration = turnDuration; _fps = fps;
        Instance = this;
    }

    // maxTurns를 넘기면 무승부(Loser == null).
    public void Run(int maxTurns)
    {
        AddDumpEffect.ResetTracking();
        // 전투마다 시계를 0부터 — 누적하면 float 정밀도가 떨어져 Time.time이 더 이상 증가하지 않는다
        // (AI의 반응 지연이 영원히 안 끝나 위협을 못 보게 됨).
        Time.time = 0f;
        Time.frameCount = 0;
        float dt = 1f / _fps;
        _turn = 0;
        while (CurrentState != BattleState.BattleFinish && _turn < maxTurns)
        {
            _turn++;
            CurrentState = BattleState.TurnStart;
            _a.OnTurnStart();
            _b.OnTurnStart();
            CurrentState = BattleState.Turn;

            _remaining = _turnDuration;
            while (_remaining > 0f)
            {
                Time.frameCount++;
                Time.time += dt;
                Time.deltaTime = dt;
                _remaining -= dt;
                // 실제 게임은 두 MonoBehaviour의 Update 순서가 고정이 아니므로 프레임마다 순서를 섞는다.
                if (Random.value < 0.5f) { _a.UpdateAi(); _b.UpdateAi(); }
                else { _b.UpdateAi(); _a.UpdateAi(); }
            }

            CurrentState = BattleState.TurnEnd;
            ResolveTurnEnd();
            if (CurrentState != BattleState.BattleFinish) CurrentState = BattleState.Turn;
        }
    }

    private void ResolveTurnEnd()
    {
        _a.TickQueue();
        _b.TickQueue();

        _a.ResolveReadyCards(false);
        if (CurrentState == BattleState.BattleFinish) return;
        _b.ResolveReadyCards(false);
        if (CurrentState == BattleState.BattleFinish) return;

        _a.TickTurnEndEffects();
        if (CurrentState == BattleState.BattleFinish) return;
        _b.TickTurnEndEffects();
        if (CurrentState == BattleState.BattleFinish) return;

        _a.ResolveReadyCards(true);
        _b.ResolveReadyCards(true);
        _a.OnTurnEnd();
        _b.OnTurnEnd();
    }

    public void NotifyDefeat(CharacterManager loser)
    {
        if (CurrentState == BattleState.BattleFinish) return;
        CurrentState = BattleState.BattleFinish;
        Loser = loser;
    }

    public CharacterManager GetOpponent(CharacterManager user) => user == _a ? _b : _a;
    public int GetCurrentTurn() => _turn;
    public float GetTurnDuration() => _turnDuration;
    public float GetRemainingTurnTime() => _remaining;

    public BattleSnapshot BuildSnapshot(CharacterManager self)
    {
        CharacterManager opponent = GetOpponent(self);
        return new BattleSnapshot(
            self, opponent,
            self.GetHealth(), self.getmaxHealth(), self.GetDefense(), self.GetCost(), self.GetIsGuard(),
            self.GetEffects(), self.GetHand(), self.GetQueue(), self.QueueHasFreeSlot(), self.GetDeck(),
            opponent.GetHealth(), opponent.getmaxHealth(), opponent.GetDefense(), opponent.GetCost(),
            opponent.GetEffects(), opponent.GetQueue(),
            GetCurrentTurn(), GetTurnDuration(), GetRemainingTurnTime());
    }
}
