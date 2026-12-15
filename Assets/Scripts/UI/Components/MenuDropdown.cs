using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Fits the canonical menu selector popup to its current choices without changing native TMP interaction.
/// </summary>
public sealed class MenuDropdown : TMP_Dropdown
{
    private const int _maximumVisibleOptions = 8;
    private float textItemHeight;
    private Vector2 textItemMin;
    private Vector2 textItemMax;
    private Vector2 textCaptionMin;
    private Vector2 textCheckmarkPosition;
    private TextWrappingModes textItemWrapping;
    private TextOverflowModes textItemOverflow;
    private bool capturedTextLayout;
    private Func<int, Task<Sprite>> loadOptionImage;
    private int nextOptionIndex;

    /// <summary>
    /// Determines which rows can be selected when the popup opens.
    /// </summary>
    public Predicate<int> CanSelectOption { get; set; }

    /// <summary>
    /// Presents native text and optional image choices using the same selector and popup.
    /// </summary>
    /// <param name="choices">The choices and any thumbnails supplied by the owning view.</param>
    /// <param name="loadImage">Optionally resolves an unloaded thumbnail when its row opens.</param>
    public void SetOptions(List<OptionData> choices, Func<int, Task<Sprite>> loadImage = null)
    {
        loadOptionImage = loadImage;
        if (!capturedTextLayout)
        {
            textItemHeight = ((RectTransform)itemText.transform.parent).rect.height;
            textItemMin = itemText.rectTransform.offsetMin;
            textItemMax = itemText.rectTransform.offsetMax;
            textCaptionMin = captionText.rectTransform.offsetMin;
            textCheckmarkPosition = itemText
                .GetComponentInParent<Toggle>(true)
                .graphic.rectTransform.anchoredPosition;
            textItemWrapping = itemText.textWrappingMode;
            textItemOverflow = itemText.overflowMode;
            capturedTextLayout = true;
        }
        bool hasImages = loadOptionImage != null || choices.Any(choice => choice.image != null);
        RectTransform item = (RectTransform)itemText.transform.parent;
        item.SetSizeWithCurrentAnchors(
            RectTransform.Axis.Vertical,
            hasImages ? Mathf.Max(64, textItemHeight) : textItemHeight
        );
        itemText.rectTransform.offsetMin = hasImages
            ? new Vector2(108, -item.rect.height + 4)
            : textItemMin;
        itemText.rectTransform.offsetMax = hasImages ? new Vector2(textItemMax.x, -4) : textItemMax;
        captionText.rectTransform.offsetMin = hasImages
            ? textCaptionMin + new Vector2(32, 0)
            : textCaptionMin;
        itemText.textWrappingMode = hasImages ? TextWrappingModes.Normal : textItemWrapping;
        itemText.overflowMode = hasImages ? TextOverflowModes.Ellipsis : textItemOverflow;
        RectTransform checkmark = item.GetComponent<Toggle>().graphic.rectTransform;
        checkmark.anchoredPosition = hasImages
            ? new Vector2(textCheckmarkPosition.x, -(item.rect.height - checkmark.rect.height) / 2)
            : textCheckmarkPosition;
        if (itemImage != null)
        {
            itemImage.gameObject.SetActive(hasImages);
            itemImage.preserveAspect = true;
            UILayout.SetSourceRect(
                itemImage.rectTransform,
                28,
                4,
                72,
                Mathf.Max(1, Mathf.RoundToInt(item.rect.height - 8))
            );
        }
        if (captionImage != null)
        {
            captionImage.gameObject.SetActive(hasImages);
            captionImage.preserveAspect = true;
            RectTransform image = captionImage.rectTransform;
            image.anchorMin = image.anchorMax = image.pivot = new Vector2(0, 0.5f);
            image.anchoredPosition = new Vector2(textCaptionMin.x, 0);
            image.sizeDelta = new Vector2(26, 26);
        }
        ClearOptions();
        AddOptions(choices);
    }

    /// <summary>
    /// Loads the current caption's image while the popup is closed.
    /// </summary>
    public void LoadSelectedImage()
    {
        if (
            !MultiSelect
            && loadOptionImage != null
            && options.ElementAtOrDefault(value) is { } option
            && option.image == null
        )
            ApplyOptionImage(value, option, null, loadOptionImage(value));
    }

    /// <summary>
    /// Sizes the shared popup from its authored item height before TMP creates the interactive list.
    /// </summary>
    /// <param name="templateObject">The canonical menu popup template.</param>
    /// <returns>The native interactive dropdown list.</returns>
    protected override GameObject CreateDropdownList(GameObject templateObject)
    {
        nextOptionIndex = MultiSelect ? -2 : 0;
        RectTransform popup = (RectTransform)templateObject.transform;
        RectTransform item = (RectTransform)itemText.transform.parent;
        float itemHeight = item.rect.height;
        popup.SetSizeWithCurrentAnchors(
            RectTransform.Axis.Vertical,
            Mathf.Min(options.Count, _maximumVisibleOptions) * itemHeight + 4f
        );
        RectTransform content = (RectTransform)item.parent;
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, itemHeight);
        ScrollRect scroll = popup.GetComponent<ScrollRect>();
        bool requiresScrollbar = options.Count > _maximumVisibleOptions;
        scroll.vertical = requiresScrollbar;
        scroll.scrollSensitivity = itemHeight;
        scroll.verticalScrollbar.gameObject.SetActive(requiresScrollbar);
        RectTransform viewport = scroll.viewport;
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(2f, 2f);
        viewport.offsetMax = new Vector2(requiresScrollbar ? -16f : -2f, -2f);
        return base.CreateDropdownList(templateObject);
    }

    /// <summary>
    /// Binds the option's availability and deferred thumbnail to its native dropdown row.
    /// </summary>
    /// <param name="itemTemplate">The shared row template.</param>
    /// <returns>The interactive row for the option.</returns>
    protected override DropdownItem CreateItem(DropdownItem itemTemplate)
    {
        DropdownItem item = base.CreateItem(itemTemplate);
        int index = nextOptionIndex++;
        if (index < 0)
            return item;
        if (CanSelectOption?.Invoke(index) == false)
        {
            item.toggle.interactable = false;
            item.text?.canvasRenderer.SetAlpha(0.6f);
        }
        if (loadOptionImage != null && options[index].image == null)
            ApplyOptionImage(index, options[index], item, loadOptionImage(index));
        return item;
    }

    /// <summary>
    /// Displays loaded artwork only while the dropdown still represents the same option.
    /// </summary>
    /// <param name="index">The option's source index.</param>
    /// <param name="option">The option represented by the original row.</param>
    /// <param name="item">The open popup's row, which may close during loading.</param>
    /// <param name="loading">The optional thumbnail request.</param>
    private async void ApplyOptionImage(
        int index,
        OptionData option,
        DropdownItem item,
        Task<Sprite> loading
    )
    {
        Sprite sprite = await loading;
        if (
            this == null
            || sprite == null
            || !ReferenceEquals(options.ElementAtOrDefault(index), option)
        )
            return;

        option.image = sprite;
        Image thumbnail = item?.image;
        if (thumbnail != null)
        {
            thumbnail.sprite = sprite;
            thumbnail.enabled = option.color.a > 0;
        }
        if (MultiSelect || index == value)
            RefreshShownValue();
    }
}
