using UnityEngine;

// TutorialTarget이 지금 화면의 어디에 있는지(월드 좌표 사각형) 찾는다. 카드 오브젝트는 풀에서
// 재사용되므로 결과를 들고 있지 말고 매 프레임 다시 부를 것.
public static class TutorialTargetResolver
{
    // 대상이 아직 없을 때(빈 손패/큐 슬롯, 빈 효과 목록) 대신 쓰는 크기.
    private static readonly Vector2 EmptyCardSize = new Vector2(2f, 2.4f);
    private static readonly Vector2 EmptySize = new Vector2(1f, 1f);

    public static Rect Resolve(TutorialStep step, BattleManager battle, Vector2 screenCenter)
    {
        CharacterManager player = battle.GetPlayer();
        CharacterManager enemy = battle.GetEnemy();
        int slot = step.targetSlot;

        switch (step.target)
        {
            case TutorialTarget.PlayerHandCard:
                return Card(player.GetHandCardObject(slot), player.GetHandSlot(slot));
            case TutorialTarget.PlayerHandCardCost:
            case TutorialTarget.PlayerHandCardCooldown:
            case TutorialTarget.PlayerHandCardEffects:
                return CardPart(step.target, player.GetHandCardObject(slot), player.GetHandSlot(slot));
            case TutorialTarget.PlayerQueueCard:
                return Card(player.GetQueueCardObject(slot), player.GetQueueSlot(slot));
            case TutorialTarget.EnemyHandCard:
                return Card(enemy.GetHandCardObject(slot), enemy.GetHandSlot(slot));
            case TutorialTarget.EnemyQueueCard:
                return Card(enemy.GetQueueCardObject(slot), enemy.GetQueueSlot(slot));

            case TutorialTarget.PlayerHp:      return Area(player.GetHpAnchor(), screenCenter);
            case TutorialTarget.EnemyHp:       return Area(enemy.GetHpAnchor(), screenCenter);
            case TutorialTarget.PlayerCost:    return Area(player.GetCostAnchor(), screenCenter);
            case TutorialTarget.EnemyCost:     return Area(enemy.GetCostAnchor(), screenCenter);
            case TutorialTarget.PlayerDefense: return Area(player.GetDefenseAnchor(), screenCenter);
            case TutorialTarget.EnemyDefense:  return Area(enemy.GetDefenseAnchor(), screenCenter);
            case TutorialTarget.PlayerEffects: return Area(player.GetEffectListAnchor(), screenCenter);
            case TutorialTarget.EnemyEffects:  return Area(enemy.GetEffectListAnchor(), screenCenter);
            case TutorialTarget.TurnTimer:     return Area(battle.GetTurnDisplayAnchor(), screenCenter);
            case TutorialTarget.CooldownScale: return Area(battle.GetScaleAnchor(), screenCenter);

            case TutorialTarget.HpBars:
                return Union(Area(player.GetHpAnchor(), screenCenter), Area(enemy.GetHpAnchor(), screenCenter));
            case TutorialTarget.PlayerHand:
                Rect hand = Card(player.GetHandCardObject(0), player.GetHandSlot(0));
                for (int i = 1; i < player.GetHand().Length; i++)
                    hand = Union(hand, Card(player.GetHandCardObject(i), player.GetHandSlot(i)));
                return hand;

            default:
                return new Rect(screenCenter, Vector2.zero);
        }
    }

    private static Rect Card(GameObject card, Transform slot)
    {
        if (card != null && card.TryGetComponent(out CardVisual visual))
        {
            // 뒷면 카드는 앞면 배경이 꺼져 있어 bounds를 믿을 수 없으므로 켜져 있는 것들로 구한다.
            SpriteRenderer background = visual.GetBackgroundRenderer();
            if (background.gameObject.activeInHierarchy) return ToRect(background.bounds);
            if (TryCombine(card.transform, out Rect rect)) return rect;
        }
        return Centered(slot != null ? (Vector2)slot.position : Vector2.zero, EmptyCardSize);
    }

    private static Rect CardPart(TutorialTarget part, GameObject card, Transform slot)
    {
        if (card == null || !card.TryGetComponent(out CardVisual visual)) return Card(card, slot);

        Transform anchor = part == TutorialTarget.PlayerHandCardCost ? visual.GetCostAnchor()
            : part == TutorialTarget.PlayerHandCardCooldown ? visual.GetCooldownAnchor()
            : visual.GetEffectAnchor();
        return Area(anchor, card.transform.position);
    }

    // anchor 자신이 그림이면 그 크기만 쓴다(예: 턴 표시 밑에는 화면을 가로지르는 눈금이 자식으로 있다).
    // 아니면 켜져 있는 자식들을 모두 감싸는 사각형을 쓴다.
    private static Rect Area(Transform anchor, Vector2 fallback)
    {
        if (anchor == null) return Centered(fallback, EmptySize);
        if (anchor.TryGetComponent(out SpriteRenderer own) && own.enabled && own.sprite != null)
            return ToRect(own.bounds);
        return TryCombine(anchor, out Rect rect) ? rect : Centered(anchor.position, EmptySize);
    }

    private static bool TryCombine(Transform root, out Rect rect)
    {
        bool found = false;
        Bounds total = default;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || renderer.bounds.size.sqrMagnitude < 0.0001f) continue;
            if (found) total.Encapsulate(renderer.bounds);
            else total = renderer.bounds;
            found = true;
        }
        rect = ToRect(total);
        return found;
    }

    private static Rect Union(Rect a, Rect b) =>
        Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

    private static Rect ToRect(Bounds bounds) => new Rect(bounds.min, bounds.size);

    private static Rect Centered(Vector2 center, Vector2 size) => new Rect(center - size * 0.5f, size);
}
