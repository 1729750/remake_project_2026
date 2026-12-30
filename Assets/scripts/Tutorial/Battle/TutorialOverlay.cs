using UnityEngine;

// 화면 맨 위에 덮는 튜토리얼 표시물: 구멍 뚫린 어두운 막(패널 4장), 테두리, 설명창.
// 강조할 오브젝트는 건드리지 않고 넘겨받은 월드 좌표 사각형에만 맞춰 그리므로, 기존 프리팹이나
// 씬에 아무것도 추가할 필요가 없다. 막과 테두리는 코드로 만들고, 설명창은 TutorialPopup 프리팹을 불러온다.
public class TutorialOverlay : MonoBehaviour
{
    private const string Layer = "UI";
    // FadeOverlay(1000)보다 위.
    private const int BaseOrder = 2000;
    private const float ScreenMargin = 1f;

    private static Sprite _pixel;

    // 위, 아래, 왼쪽, 오른쪽 순서
    private readonly SpriteRenderer[] _dims = new SpriteRenderer[4];
    private readonly SpriteRenderer[] _frames = new SpriteRenderer[4];
    private SpriteRenderer _backdrop;
    private TutorialPopup _popup;

    public static TutorialOverlay Create(Transform parent)
    {
        var go = new GameObject("TutorialOverlay");
        go.transform.SetParent(parent, false);
        return go.AddComponent<TutorialOverlay>();
    }

    private void Awake()
    {
        _backdrop = CreateRect("Backdrop", BaseOrder - 1);
        for (int i = 0; i < 4; i++)
        {
            _dims[i] = CreateRect("Dim" + i, BaseOrder);
            _frames[i] = CreateRect("Frame" + i, BaseOrder + 1);
        }
        _popup = TutorialPopup.Create(transform, BaseOrder);
        Hide();
    }

    public void Hide() => gameObject.SetActive(false);

    // highlight가 null이면 구멍 없이 화면 전체를 어둡게 한다.
    public void Show(TutorialSequence style, Rect view, Rect? highlight, Rect box, string message, string hint,
        Sprite icon = null, Sprite backdrop = null)
    {
        gameObject.SetActive(true);

        SetBackdrop(backdrop, view);
        view = Expand(view, ScreenMargin);
        Rect hole = highlight ?? new Rect(view.center, Vector2.zero);
        SetAround(_dims, view, hole);
        foreach (SpriteRenderer dim in _dims)
            dim.color = style.dimColor;

        Color frameColor = style.frameColor;
        frameColor.a *= 0.65f + 0.35f * Mathf.Cos(Time.unscaledTime * 5f);
        SetAround(_frames, Expand(hole, style.frameThickness), hole);
        foreach (SpriteRenderer frame in _frames)
        {
            frame.enabled = highlight.HasValue;
            frame.color = frameColor;
        }

        _popup.Show(box, icon, message, hint);
    }

    // 그림의 높이를 화면 높이에 맞춘다(기존 튜토리얼 화면 그림은 16:9 전체 화면이다).
    private void SetBackdrop(Sprite sprite, Rect view)
    {
        _backdrop.enabled = sprite != null;
        if (sprite == null) return;
        _backdrop.sprite = sprite;
        float scale = view.height / sprite.bounds.size.y;
        _backdrop.transform.localScale = new Vector3(scale, scale, 1f);
        _backdrop.transform.position = (Vector3)view.center - sprite.bounds.center * scale;
    }

    // outer에서 inner를 뺀 나머지를 사각형 4장으로 채운다.
    private static void SetAround(SpriteRenderer[] parts, Rect outer, Rect inner)
    {
        float left = Mathf.Clamp(inner.xMin, outer.xMin, outer.xMax);
        float right = Mathf.Clamp(inner.xMax, outer.xMin, outer.xMax);
        float bottom = Mathf.Clamp(inner.yMin, outer.yMin, outer.yMax);
        float top = Mathf.Clamp(inner.yMax, outer.yMin, outer.yMax);

        SetRect(parts[0], Rect.MinMaxRect(outer.xMin, top, outer.xMax, outer.yMax));
        SetRect(parts[1], Rect.MinMaxRect(outer.xMin, outer.yMin, outer.xMax, bottom));
        SetRect(parts[2], Rect.MinMaxRect(outer.xMin, bottom, left, top));
        SetRect(parts[3], Rect.MinMaxRect(right, bottom, outer.xMax, top));
    }

    private static Rect Expand(Rect rect, float amount) =>
        Rect.MinMaxRect(rect.xMin - amount, rect.yMin - amount, rect.xMax + amount, rect.yMax + amount);

    private static void SetRect(SpriteRenderer target, Rect rect)
    {
        target.transform.position = rect.center;
        target.transform.localScale = new Vector3(rect.width, rect.height, 1f);
    }

    private SpriteRenderer CreateRect(string objectName, int order)
    {
        // 1x1 월드 단위 흰 사각형. localScale이 곧 크기가 된다.
        if (_pixel == null)
        {
            Texture2D white = Texture2D.whiteTexture;
            _pixel = Sprite.Create(white, new Rect(0f, 0f, white.width, white.height), new Vector2(0.5f, 0.5f), white.width);
        }

        var go = new GameObject(objectName);
        go.transform.SetParent(transform, false);
        var rect = go.AddComponent<SpriteRenderer>();
        rect.sprite = _pixel;
        rect.sortingLayerName = Layer;
        rect.sortingOrder = order;
        return rect;
    }
}
