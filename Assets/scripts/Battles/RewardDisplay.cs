using TMPro;
using UnityEngine;

// RewardDisplay 프리팹 루트에 부착. 보상 방식(카드 획득/제거/강화) 하나를 그림+글자로 표시하고
// HighLight를 켜고 끈다. 카드나 강화 후보처럼 카드 정보를 보여주는 일은 Card 프리팹(CardVisual)이 맡는다.
//
// 프리팹 위계: RewardDisplay > RewardSprite > HighLight, RewardDisplay > RewardText
public class RewardDisplay : MonoBehaviour
{
    private SpriteRenderer _rewardSprite;
    private GameObject _highlight;
    private TMP_Text _rewardText;
    private HighlightScaler _highlightScaler;

    private void Awake()
    {
        _rewardSprite = transform.Find("RewardSprite").GetComponent<SpriteRenderer>();
        _highlight = transform.Find("RewardSprite/HighLight").gameObject;
        _highlight.SetActive(false);
        _rewardText = transform.Find("RewardText").GetComponent<TMP_Text>();
        _highlightScaler = HighlightScaler.Attach(gameObject);
    }

    // 포인터 판정 영역(PointerTarget.Attach의 area) 겸 가로 배치 간격의 기준 크기.
    public SpriteRenderer GetPointerArea() => _rewardSprite;

    public void Init(string rewardText, Sprite rewardSprite)
    {
        _rewardText.text = rewardText;
        _rewardSprite.sprite = rewardSprite;
    }

    public void SetSelected(bool selected)
    {
        _highlight.SetActive(selected);
        _highlightScaler.SetHighlighted(selected);
    }
}
