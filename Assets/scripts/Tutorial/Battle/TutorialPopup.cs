using TMPro;
using UnityEngine;

// 튜토리얼 설명창. Resources/Prefabs/TutorialManager 프리팹(PopupManager 프리팹의 복사본) 루트에 붙는다.
// 배경 그림, 글꼴, 글씨 크기/색, 여백은 전부 프리팹에서 정하고, 여기서는 단계마다 다른 창 크기에 맞춰
// 배치만 다시 한다: 배경은 9-slice로 늘리고, 본문은 프리팹에서의 상하좌우 여백을, 아이콘은 왼쪽 변과의
// 거리를, 조작 안내는 오른쪽 아래 모서리와의 거리를 유지한다.
public class TutorialPopup : MonoBehaviour
{
    private const string PrefabPath = "Prefabs/TutorialManager";

    [SerializeField] private TMP_Text hintText;

    private PopupComponent _popup;
    private SpriteRenderer _background;
    private Transform _icon;
    private RectTransform _body;

    // 프리팹에서 읽어둔 원래 배치
    private Vector2 _bodyMarginMin; // 왼쪽, 아래
    private Vector2 _bodyMarginMax; // 오른쪽, 위
    private float _iconFromLeft;
    private Vector2 _hintFromCorner;

    // 막과 테두리보다 위에 그려지도록 프리팹 안의 앞뒤 순서는 유지한 채 전체를 baseOrder만큼 올린다.
    public static TutorialPopup Create(Transform parent, int baseOrder)
    {
        TutorialPopup popup = Instantiate(Resources.Load<TutorialPopup>(PrefabPath), parent, false);
        foreach (Renderer part in popup.GetComponentsInChildren<Renderer>(true))
            part.sortingOrder += baseOrder;
        return popup;
    }

    private void Awake()
    {
        _popup = GetComponentInChildren<PopupComponent>(true);
        _background = _popup.GetComponent<SpriteRenderer>();
        _icon = _popup.transform.Find("Icon");
        _body = (RectTransform)_popup.transform.Find("Text");

        Vector2 half = _background.size * 0.5f;
        Vector2 center = _body.anchoredPosition;
        Vector2 bodyHalf = _body.sizeDelta * 0.5f;
        _bodyMarginMin = center - bodyHalf + half;
        _bodyMarginMax = half - center - bodyHalf;
        _iconFromLeft = _icon.localPosition.x + half.x;
        _hintFromCorner = hintText.rectTransform.anchoredPosition - new Vector2(half.x, -half.y);
    }

    // box: 월드 좌표에서 설명창이 차지할 사각형.
    public void Show(Rect box, Sprite icon, string message, string hint)
    {
        transform.position = box.center;
        Vector2 size = box.size / (Vector2)transform.lossyScale;
        Vector2 half = size * 0.5f;
        _background.size = size;

        bool hasIcon = icon != null;
        _icon.gameObject.SetActive(hasIcon);
        _icon.localPosition = new Vector3(_iconFromLeft - half.x, _icon.localPosition.y, 0f);

        // 아이콘이 없으면 비워둔 왼쪽 자리까지 본문이 쓴다.
        Vector2 min = _bodyMarginMin - half;
        Vector2 max = half - _bodyMarginMax;
        if (!hasIcon) min.x = _bodyMarginMax.x - half.x;
        _body.anchoredPosition = (min + max) * 0.5f;
        _body.sizeDelta = Vector2.Max(max - min, Vector2.zero);

        hintText.rectTransform.anchoredPosition = new Vector2(half.x, -half.y) + _hintFromCorner;
        hintText.text = hint ?? string.Empty;
        _popup.SetEffect(icon, message ?? string.Empty);
    }
}
