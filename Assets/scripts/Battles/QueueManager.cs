using System.Collections.Generic;
using UnityEngine;

public class QueueManager
{
    private const int QueueSize = 3;
    private CardInstance[] _queue = new CardInstance[QueueSize];
    private GameObject[] _cardObjects = new GameObject[QueueSize];

    private Transform[] _slots;
    private readonly GameObjectPool _cardPool;
    // 공격 카드가 발동할 때 날아갈 높이(중앙 HP 라인). 없으면 연출 없이 바로 사라진다.
    private readonly Transform _hpLine;

    public QueueManager(GameObject slotsRoot, GameObjectPool cardPool, Transform hpLine = null)
    {
        _hpLine = hpLine;
        _slots = BuildSlots(slotsRoot);
        _cardPool = cardPool;
    }

    private static Transform[] BuildSlots(GameObject root)
    {
        if (root == null) return null;

        var slots = new List<Transform>();
        foreach (Transform child in root.transform)
            slots.Add(child);
        return slots.ToArray();
    }

    public bool AddCard(CardInstance card, GameObject cardObject)
    {
        for (int i = 0; i < QueueSize; i++)
        {
            if (_queue[i] == null)
            {
                _queue[i] = card;
                _cardObjects[i] = cardObject;
                if (cardObject != null)
                    card.SetFace(true);
                for (int j = i; j > 0; j--)
                {
                    if (_queue[j].GetCooldownLeft() < _queue[j - 1].GetCooldownLeft())
                    {
                        (_queue[j], _queue[j - 1]) = (_queue[j-1], _queue[j]);
                        (_cardObjects[j], _cardObjects[j - 1]) = (_cardObjects[j - 1], _cardObjects[j]);
                    }
                    else
                    {
                        break;
                    }
                }
                MoveVisualsToSlots();

                return true;
            }
        }

        return false;
    }

    private void MoveVisualsToSlots()
    {
        if (_slots == null) return;

        for (int i = 0; i < QueueSize && i < _slots.Length; i++)
        {
            if (_cardObjects[i] == null || _slots[i] == null) continue;

            _cardObjects[i].transform.SetParent(_slots[i], true);
            if (_queue[i] != null)
                _queue[i].MoveTo(_slots[i].position);
            else
                _cardObjects[i].transform.position = _slots[i].position;
        }
    }

    // 전투가 끝났을 때 큐를 소유자의 덱으로 되돌리지 않고 그대로 비운다.
    public void ClearQueue()
    {
        for (int i = 0; i < QueueSize; i++)
        {
            _queue[i] = null;
            ReleaseCardVisual(i);
        }
    }

    public CardInstance[] GetQueue() => _queue;
    public GameObject GetCardObject(int index) => (index >= 0 && index < _cardObjects.Length) ? _cardObjects[index] : null;
    public Transform GetSlot(int index) => (_slots != null && index >= 0 && index < _slots.Length) ? _slots[index] : null;

    public bool HasFreeSlot()
    {
        for (int i = 0; i < QueueSize; i++)
            if (_queue[i] == null) return true;
        return false;
    }

    public void TickCooldowns(int tick = 1)
    {
        for (int i = 0; i < QueueSize; i++)
        {
            if (_queue[i] == null) continue;

            // Quicker 등으로 빨라진 틱 속도는 Continuous 카드에는 적용하지 않는다.
            _queue[i].TickCooldown(_queue[i].IsContinuousCard() ? 1 : tick);
        }
    }

    // 큐에 있는 카드들의 대기 연출을 지금 쿨다운에 맞춘다. tick은 다음 TickCooldowns에 들어갈 값 —
    // Quicker로 한 턴에 2씩 줄어들면 쿨다운 2인 공격 카드도 이번 턴 종료에 발동하기 때문이다.
    public void RefreshMotions(int tick)
    {
        for (int i = 0; i < QueueSize; i++)
            _queue[i]?.UpdateQueueMotion(_queue[i].GetCooldownLeft() <= tick);
    }

    // 쿨다운이 다 된 카드 중 continuousCards에 해당하는 종류만 발동시킨다. BattleManager가 양쪽의
    // Instant 카드를 먼저, Continuous 카드를 나중에 발동시키므로, 같은 턴 종료에 끝나는 방어/버프는
    // 그 턴에 떨어지는 공격까지는 유지된다(양쪽 모두 동일하게).
    public void ResolveReadyCards(CharacterManager characterManager, bool continuousCards)
    {
        for (int i = 0; i < QueueSize; i++)
        {
            CardInstance card = _queue[i];
            if (card == null || !card.IsReady() || card.IsContinuousCard() != continuousCards) continue;

            _queue[i] = null;
            if (continuousCards) ReleaseCardVisual(i);
            else StrikeCardVisual(i, card);
            characterManager.PlayCard(card);
        }
        CompactQueue();
    }

    private void CompactQueue()
    {
        int write = 0;
        for (int read = 0; read < QueueSize; read++)
        {
            if (_queue[read] == null) continue;

            if (write != read)
            {
                _queue[write] = _queue[read];
                _cardObjects[write] = _cardObjects[read];
                _queue[read] = null;
                _cardObjects[read] = null;
            }
            write++;
        }
        MoveVisualsToSlots();
    }

    // 공격 카드의 오브젝트를 큐에서 떼어내 HP 라인으로 날려 보내고, 도착하면 풀에 반납한다. 연출일 뿐이라
    // 피해 계산과 턴 진행은 기다리지 않는다. 날아가는 동안은 활성 상태라 풀이 다른 카드에 내주지 않는다.
    private void StrikeCardVisual(int index, CardInstance card)
    {
        GameObject cardObject = _cardObjects[index];
        CardVisual visual = card.GetVisual();
        if (cardObject == null || visual == null || _hpLine == null)
        {
            ReleaseCardVisual(index);
            return;
        }

        _cardObjects[index] = null;
        Vector3 from = cardObject.transform.position;
        visual.StrikeTo(new Vector3(from.x, _hpLine.position.y, from.z), () => _cardPool?.Release(cardObject));
    }

    private void ReleaseCardVisual(int index)
    {
        if (_cardObjects[index] != null)
        {
            _cardPool?.Release(_cardObjects[index]);
            _cardObjects[index] = null;
        }
    }
}
