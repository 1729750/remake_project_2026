using System;
using System.Collections.Generic;
using UnityEngine;

public class HandManager
{
    private const int HandSize = 4;
    private readonly CardInstance[] _hand = new CardInstance[HandSize];
    private int _selectedIndex = -1;
    private readonly GameObject[] _cardObjects = new GameObject[HandSize];
    // 손패 슬롯별 카드의 PointerTarget. 카드 오브젝트는 풀에서 손패/큐/상대 손패를 오가며 재활용되므로,
    // 손패에 들어올 때 구독하고 떠날 때(DetachPointer) 반드시 해제한다 — 안 그러면 큐로 넘어간 카드의
    // 클릭이 이 손패로 들어오거나, 같은 오브젝트가 다시 손패에 오면 이중 구독된다.
    private readonly PointerTarget[] _pointerTargets = new PointerTarget[HandSize];

    private readonly CharacterManager _characterManager;
    private readonly Transform[] _slots;
    private readonly GameObjectPool _cardPool;
    private readonly bool _isHandVisualized;
    // BattleManager가 넘겨준, 전투 화면(양쪽 CharacterManager)이 공유하는 팝업 인스턴스
    // (씬 전역 static Instance 대신 화면별로 분리된 팝업을 쓰기 위함).
    private readonly PopupManager _popupManager;

    public HandManager(CharacterManager characterManager, GameObject slotsRoot, bool isHandVisualized, PopupManager popupManager, GameObjectPool cardPool)
    {
        _characterManager = characterManager;
        _slots = BuildSlots(slotsRoot);
        _cardPool = cardPool;
        _isHandVisualized = isHandVisualized;
        _popupManager = popupManager;
    }

    private static Transform[] BuildSlots(GameObject root)
    {
        if (root == null) return null;

        var slots = new List<Transform>();
        foreach (Transform child in root.transform)
                    slots.Add(child);
        return slots.ToArray();
    }

    public void FillHand()
    {
        for (int i = 0; i < HandSize; i++)
        {
            if (_hand[i] == null)
            {
                _hand[i] = _characterManager.DrawCard();
                if (_hand[i] != null)
                    CreateCardVisual(i);
            }
        }
        // 새로 채워진 슬롯의 카드는 CardVisual.Awake에서 이미 비선택 상태로 시작하고, 기존에
        // 있던 카드는 이 루프에서 손대지 않으니(if _hand[i] == null일 때만 새로 만듦) 선택 상태가
        // 그대로 유지된다 — 그래서 지금 선택돼 있던 슬롯 하나만 다시 확인해주면 된다.
        ApplySelection(-1, _selectedIndex);
    }

    private void CreateCardVisual(int i)
    {
        if (_slots == null || _cardPool == null) return;

        GameObject obj = _cardPool.Get();
        obj.transform.SetParent(_slots[i]);
        obj.transform.localPosition = Vector3.zero;
        var visual = obj.GetComponent<CardVisual>();
        if (visual == null)
            visual = obj.AddComponent<CardVisual>();
        // 풀에서 재활용된 오브젝트라면 이전 카드가 남긴 선택 하이라이트/이동 애니메이션 상태를 먼저 지운다.
        visual.ResetForReuse();
        visual.SetPopupManager(_popupManager);
        _hand[i].SetVisual(visual);
        _hand[i].SetFace(_isHandVisualized);
        _hand[i].RefreshDisplay(_characterManager);
        _cardObjects[i] = obj;

        PointerTarget pointer = PointerTarget.Attach(obj, visual.GetBackgroundRenderer());
        pointer.Clicked += OnCardClicked;
        _pointerTargets[i] = pointer;
    }

    // 손패 i번 슬롯 카드 클릭 = 키보드 PlayCard(i+1)과 똑같이 CharacterManager.SelectCard(i)를 부른다
    // (바로 낼 수 있으면 사용, 아니면 예약 — 판단은 전부 SelectCard 쪽). 단, 플레이어 쪽 손패이고 지금
    // 전투 입력을 받을 차례일 때만이다 — 키보드는 입력 스택이 걸러주지만 마우스는 직접 확인해야 한다.
    private void OnCardClicked(PointerTarget target)
    {
        int index = Array.IndexOf(_pointerTargets, target);
        if (index < 0 || !_characterManager.IsPointerInputActive()) return;
        _characterManager.SelectCard(index);
    }

    // 카드가 손패 i번 슬롯을 떠날 때(큐로 편입/덱으로 반환/전투 종료) 부른다.
    private void DetachPointer(int i)
    {
        if (_pointerTargets[i] == null) return;
        _pointerTargets[i].Clicked -= OnCardClicked;
        _pointerTargets[i] = null;
    }

    // 매 턴 종료마다 CharacterManager가 호출해, 손패 카드들의 비용/효과 표시를 현재 버프 상태에 맞게 갱신한다.
    public void RefreshHandDisplay()
    {
        for (int i = 0; i < HandSize; i++)
            _hand[i]?.RefreshDisplay(_characterManager);
    }

    // 손패 전체를 소유자의 덱으로 되돌린다 (ReDraw용)
    public void ReturnHandToDeck()
    {
        for (int i = 0; i < HandSize; i++)
        {
            if (_hand[i] == null) continue;
            bool trigger = false;
            foreach (CardEffect cardEffect in _hand[i].GetEffects())
            {
                if (cardEffect.GetEffect().GetEffectType() == EffectType.Preserve)
                {
                    trigger = true;
                }
            }

            if (trigger) continue;
            
            _characterManager.ReturnToDeck(_hand[i]);
            _hand[i] = null;
            DetachPointer(i);
            if (_cardObjects[i] != null)
            {
                _cardPool?.Release(_cardObjects[i]);
                _cardObjects[i] = null;
            }
        }
        UnselectCard();
    }

    // 전투가 끝났을 때 손패를 덱으로 되돌리지 않고 그대로 비운다(다음 전투는 CharacterInit이 덱을 새로 만든다).
    public void ClearHand()
    {
        for (int i = 0; i < HandSize; i++)
        {
            _hand[i] = null;
            DetachPointer(i);
            if (_cardObjects[i] != null)
            {
                _cardPool?.Release(_cardObjects[i]);
                _cardObjects[i] = null;
            }
        }
        ClearSelection();
    }

    // 카드를 선택하면(선택 대상이 바뀌는 경우 포함) Select, 선택된 카드를 다시 눌러 해제하면 Unselect.
    // MoveSelect1/2는 여기서 재생하지 않는다 — RewardManager/DeckDisplay의 WASD 커서 이동 전용.
    public void SelectCard(int index)
    {
        int previous = _selectedIndex;
        if (_selectedIndex == index) _selectedIndex = -1;
        else _selectedIndex = index;

        if (_selectedIndex != -1)
            SoundManager.Instance?.Play(EffectSound.Select);
        else if (previous != -1)
            SoundManager.Instance?.Play(EffectSound.Unselect);

        ApplySelection(previous, _selectedIndex);
    }

    public void UnselectCard()
    {
        bool wasSelected = _selectedIndex != -1;
        ClearSelection();
        if (wasSelected)
            SoundManager.Instance?.Play(EffectSound.Unselect);
    }

    // UseCard()가 확정 직후 손패에서 카드를 비울 때 쓰는, 소리 없는 선택 해제.
    // (UseCard 사운드와 겹쳐 Unselect까지 같이 울리는 것을 막는다.)
    private void ClearSelection()
    {
        int previous = _selectedIndex;
        _selectedIndex = -1;
        ApplySelection(previous, _selectedIndex);
    }

    public CardInstance[] GetHand() => _hand;
    public GameObject GetCardObject(int index) => (index >= 0 && index < _cardObjects.Length) ? _cardObjects[index] : null;
    public Transform GetSlot(int index) => (_slots != null && index >= 0 && index < _slots.Length) ? _slots[index] : null;
    public CardInstance GetSelectedCard() => (_selectedIndex >= 0 && _selectedIndex < HandSize) ? _hand[_selectedIndex] : null;

    // 현재 select된 카드를 사용한다. 선택된 게 없으면(index -1) 아래에서 그냥 실패한다.
    public bool UseCard() => UseCardImmediately(_selectedIndex);

    // select 여부와 무관하게 index의 카드를 곧장 사용(손패에서 큐로 편입)한다. 사용 가능한지
    // (코스트/큐 여유)는 CharacterManager.QueueCard가 직접 확인하고 실패하면 false를 돌려준다 —
    // 여기서는 그 결과를 그대로 따를 뿐 별도로 미리 확인하지 않는다.
    public bool UseCardImmediately(int index)
    {
        // index가 아예 없거나(선택된 카드 없음) 비어있는 슬롯이면 "시도"가 아니므로 소리 없이 실패한다
        // (OnTurnStart/OnTurnEnd가 select 여부와 무관하게 매 턴 이 함수를 재시도용으로 호출한다).
        if (index < 0 || index >= HandSize || _hand[index] == null)
            return false;

        var card = _hand[index];
        GameObject cardObject = _cardObjects[index];
        if (_characterManager.QueueCard(card, cardObject))
        {
            SoundManager.Instance?.Play(EffectSound.UseCard);
            card.SetSelected(false);
            DetachPointer(index);
            _cardObjects[index] = null;
            _hand[index] = null;
            if (_selectedIndex == index)
                ClearSelection();
            return true;
        }

        SoundManager.Instance?.Play(EffectSound.PlayDenied);
        return false;
    }

    // CardVisual.SetSelected가 select될 때마다 곧장 popupManager.Show를 부르므로, 전체 슬롯을 훑으며
    // i==_selectedIndex로 매번 다시 세팅하면(예전 방식) 방금 선택으로 켠 것 뒤에 이어지는 다른 슬롯의
    // deselect 호출이 Show(null)로 덮어써버렸다 — 그래서 손패 맨 마지막 슬롯을 고를 때만 팝업이 남고
    // 나머지는 선택해도 안 뜨는 것처럼 보였다. previous만 deselect하고 current만 select하는 딱 두
    // 번(이 순서)으로 끝내야 한다.
    private void ApplySelection(int previous, int current)
    {
        if (previous == current) return;
        if (previous >= 0 && previous < HandSize)
            _hand[previous]?.SetSelected(false);
        if (current >= 0 && current < HandSize)
            _hand[current]?.SetSelected(true);
    }
}
