using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ShadowStep.UI
{
    /// <summary>
    /// Rounded card inside the Level Select grid showing level number,
    /// 1-3 stars (filled vs outlined for accessibility), or dimmed lock icon.
    /// </summary>
    [DisallowMultipleComponent]
    public class LevelCardUI : MonoBehaviour
    {
        [SerializeField] private Button button;
        [SerializeField] private Image cardBackground;
        [SerializeField] private Image cardBorder;
        [SerializeField] private TMP_Text numberText;
        [SerializeField] private GameObject lockIcon;
        [SerializeField] private GameObject starsRow;
        [SerializeField] private Image[] starImages;
        [SerializeField] private Sprite filledStarSprite;
        [SerializeField] private Sprite outlineStarSprite;

        [Header("Colors")]
        [SerializeField] private Color unlockedBg = new Color(1f, 0.984f, 0.941f, 1f);      // #FFFBF0
        [SerializeField] private Color lockedBg = new Color(0.89f, 0.85f, 0.78f, 0.65f);
        [SerializeField] private Color normalBorder = new Color(0.835f, 0.788f, 0.714f, 1f);
        [SerializeField] private Color bossBorder = new Color(0.95f, 0.72f, 0.16f, 1f);
        [SerializeField] private Color unlockedText = new Color(0.169f, 0.165f, 0.353f, 1f); // #2B2A5A
        [SerializeField] private Color filledStarColor = new Color(1f, 0.824f, 0.247f, 1f);  // #FFD23F
        [SerializeField] private Color emptyStarColor = new Color(0.75f, 0.69f, 0.60f, 1f);

        private int _levelIndex;
        private Action<int> _onSelected;

        public void Configure(
            int levelIndex,
            int levelNumber,
            bool unlocked,
            int stars,
            Action<int> onSelected,
            bool isMiniBoss = false)
        {
            _levelIndex = levelIndex;
            _onSelected = onSelected;

            if (numberText != null)
            {
                numberText.text = levelNumber.ToString();
                numberText.gameObject.SetActive(unlocked);
                numberText.color = unlockedText;
            }

            if (cardBackground != null)
            {
                cardBackground.color = unlocked ? unlockedBg : lockedBg;
            }

            if (cardBorder != null)
            {
                cardBorder.color = (isMiniBoss && unlocked) ? bossBorder : normalBorder;
            }

            if (lockIcon != null)
            {
                lockIcon.SetActive(!unlocked);
            }

            if (starsRow != null)
            {
                starsRow.SetActive(unlocked);
            }

            if (unlocked && starImages != null)
            {
                for (int i = 0; i < starImages.Length; i++)
                {
                    if (starImages[i] == null) continue;
                    bool earned = i < stars;
                    starImages[i].sprite = earned ? filledStarSprite : outlineStarSprite;
                    starImages[i].color = earned ? filledStarColor : emptyStarColor;
                }
            }

            if (button != null)
            {
                button.interactable = unlocked;
                button.onClick.RemoveAllListeners();
                if (unlocked)
                {
                    button.onClick.AddListener(HandleClick);
                }
            }
        }

        private void HandleClick()
        {
            _onSelected?.Invoke(_levelIndex);
        }
    }
}
