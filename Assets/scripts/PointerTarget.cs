using System;
using UnityEngine;
using UnityEngine.EventSystems;

// 월드(SpriteRenderer) 오브젝트용 범용 포인터 이벤트 중계기. 자기를 누가 소유하는지 모르고, 호버/클릭이
// 일어났다는 사실만 이벤트로 알린다 — 선택 상태를 바꿀지, 바꾼다면 어떻게 바꿀지는 구독한 매니저
// (HandManager/RewardManager/MapManager 등)가 정한다. 그래서 뷰(CardVisual/RewardDisplay/MapVisual)가
// 매니저의 선택 상태를 직접 건드리는 역방향 의존이 생기지 않는다.
//
// 이 컴포넌트는 오브젝트 루트에 붙고, 콜라이더는 area SpriteRenderer의 GameObject에 붙는다:
// - Physics2DRaycaster는 히트 결과를 "콜라이더가 붙은 오브젝트의 SpriteRenderer" sortingLayer/order로
//   정렬하므로, 겹친 오브젝트 중 화면상 위에 그려진 쪽이 이벤트를 받게 하려면 렌더러와 같은 곳에 둬야 한다.
// - 포인터 이벤트는 핸들러를 가진 가장 가까운 부모로 올라가므로 루트의 이 컴포넌트가 받는다.
[DisallowMultipleComponent]
public class PointerTarget : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    public event Action<PointerTarget> Entered;
    public event Action<PointerTarget> Exited;
    public event Action<PointerTarget> Clicked;

    // root에 PointerTarget을 (없으면) 붙이고, area 크기에 맞는 BoxCollider2D를 area 오브젝트에 맞춘다.
    // 풀에서 재활용된 오브젝트에 다시 불러도 같은 컴포넌트/콜라이더를 재사용하므로 안전하다(구독 해제는
    // 호출부 책임 — 재사용 전에 반드시 -= 하거나 ClearListeners를 부를 것).
    // Canvas UI 오브젝트(Image 등)는 GraphicRaycaster가 이미 판정하므로 area를 null로 넘기면 된다 —
    // 콜라이더도, Physics2DRaycaster도 붙이지 않는다.
    public static PointerTarget Attach(GameObject root, SpriteRenderer area)
    {
        PointerTarget target = root.GetComponent<PointerTarget>();
        if (target == null)
            target = root.AddComponent<PointerTarget>();
        if (area != null)
        {
            FitCollider(area);
            EnsureRaycaster();
        }
        return target;
    }

    public void ClearListeners()
    {
        Entered = null;
        Exited = null;
        Clicked = null;
    }

    public void OnPointerEnter(PointerEventData eventData) => Entered?.Invoke(this);

    public void OnPointerExit(PointerEventData eventData) => Exited?.Invoke(this);

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        Clicked?.Invoke(this);
    }

    // area의 로컬 좌표계 기준으로 스프라이트가 그려지는 사각형에 콜라이더를 맞춘다. 콜라이더가 area와
    // 같은 오브젝트에 있으므로 이후 부모 스케일(DeckDisplay.SetSize 등)이 바뀌어도 함께 따라간다.
    private static void FitCollider(SpriteRenderer area)
    {
        Sprite sprite = area.sprite;
        if (sprite == null) return;

        BoxCollider2D box = area.GetComponent<BoxCollider2D>();
        if (box == null)
            box = area.gameObject.AddComponent<BoxCollider2D>();

        if (area.drawMode == SpriteDrawMode.Simple)
        {
            Bounds bounds = sprite.bounds;
            box.size = bounds.size;
            box.offset = bounds.center;
        }
        else
        {
            // Sliced/Tiled는 sprite 원본 크기가 아니라 SpriteRenderer.size로 그려지고, pivot 기준으로 늘어난다.
            Vector2 size = area.size;
            Vector2 pivot = new Vector2(sprite.pivot.x / sprite.rect.width, sprite.pivot.y / sprite.rect.height);
            box.size = size;
            box.offset = (new Vector2(0.5f, 0.5f) - pivot) * size;
        }
    }

    // 씬의 EventSystem이 월드의 2D 콜라이더에 포인터 이벤트를 보내려면 카메라에 Physics2DRaycaster가
    // 있어야 한다. 씬에 미리 붙여두면 이 코드는 아무 일도 하지 않는다.
    private static void EnsureRaycaster()
    {
        Camera camera = Camera.main;
        if (camera != null && camera.GetComponent<Physics2DRaycaster>() == null)
            camera.gameObject.AddComponent<Physics2DRaycaster>();
    }
}
