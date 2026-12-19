using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Compact legacy-style switches for the seven transit categories.
/// </summary>
internal sealed class TransitFilterBar
{
    private const int X = 315;
    private const int Y = 420;
    private const int Width = 31;
    private const int Height = 18;
    private static readonly Vector2Int[] Positions =
    {
        new(0, 0),
        new(31, 0),
        new(62, 0),
        new(31, 20),
        new(195, 0),
        new(226, 0),
        new(257, 0),
    };

    private static readonly (
        MapTransitType Type,
        string Label,
        string Name,
        PlanetIcon Icon
    )[] Items =
    {
        (MapTransitType.Fleet, "FLEET", "Fleets", PlanetIcon.Fleet),
        (MapTransitType.CapitalShip, "SHIP", "Capital ships", PlanetIcon.Fleet),
        (MapTransitType.Starfighter, "FTR", "Starfighters", PlanetIcon.Fleet),
        (MapTransitType.Officer, "OFF", "Officers", PlanetIcon.Mission),
        (MapTransitType.SpecialForces, "SPEC", "Special forces", PlanetIcon.Mission),
        (MapTransitType.Regiment, "TROOP", "Troops", PlanetIcon.Defense),
        (MapTransitType.Building, "BLDG", "Buildings", PlanetIcon.Facility),
    };

    private readonly RectTransform root;
    private readonly HoverTooltip tooltip;
    private readonly Image[] faces = new Image[Items.Length];
    private readonly Image[] indicators = new Image[Items.Length];
    private readonly RawImage[] icons = new RawImage[Items.Length];
    private readonly TextMeshProUGUI[] labels = new TextMeshProUGUI[Items.Length];
    private FactionTheme theme;

    public TransitFilterBar(RectTransform parent, Action<MapTransitType> toggle)
    {
        root = new GameObject(
            "TransitFilters",
            typeof(RectTransform)
        ).GetComponent<RectTransform>();
        root.SetParent(parent, false);
        UILayout.SetSourceRect(root, X, Y, 288, 38);
        tooltip = new HoverTooltip(parent, "TransitFilterTooltip");

        for (int i = 0; i < Items.Length; i++)
        {
            var item = Items[i];
            Vector2Int position = Positions[i];
            GameObject buttonObject = new(
                $"TransitFilter-{item.Type}",
                typeof(RectTransform),
                typeof(Image),
                typeof(Button),
                typeof(EventTrigger)
            );
            RectTransform buttonRect = buttonObject.GetComponent<RectTransform>();
            buttonRect.SetParent(root, false);
            UILayout.SetSourceRect(buttonRect, position.x, position.y, Width - 1, Height);
            Image border = buttonObject.GetComponent<Image>();
            border.color = new Color32(133, 140, 142, 255);
            Button button = buttonObject.GetComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => toggle(item.Type));

            faces[i] = CreateImage("Face", buttonRect, 1, 1, Width - 3, Height - 2);
            icons[i] = new GameObject(
                "Icon",
                typeof(RectTransform),
                typeof(RawImage)
            ).GetComponent<RawImage>();
            icons[i].transform.SetParent(buttonRect, false);
            icons[i].raycastTarget = false;
            UILayout.SetSourceRect(icons[i].rectTransform, 3, 3, 8, 8);

            labels[i] = new GameObject(
                "Label",
                typeof(RectTransform),
                typeof(TextMeshProUGUI)
            ).GetComponent<TextMeshProUGUI>();
            labels[i].transform.SetParent(buttonRect, false);
            labels[i].text = item.Label;
            labels[i].fontSize = 5;
            labels[i].alignment = TextAlignmentOptions.Center;
            labels[i].textWrappingMode = TextWrappingModes.NoWrap;
            labels[i].overflowMode = TextOverflowModes.Ellipsis;
            labels[i].raycastTarget = false;
            UILayout.SetSourceRect(labels[i].rectTransform, 11, 3, Width - 13, 9);
            indicators[i] = CreateImage("Indicator", buttonRect, 3, 13, Width - 7, 2);

            EventTrigger trigger = buttonObject.GetComponent<EventTrigger>();
            AddEvent(
                trigger,
                EventTriggerType.PointerEnter,
                () =>
                    tooltip.Begin(
                        () =>
                            new HoverTooltipContent(
                                $"Toggle {item.Name} in transit",
                                new RectInt(X + position.x, Y + position.y, Width - 1, Height)
                            ),
                        Time.unscaledTime
                    )
            );
            AddEvent(trigger, EventTriggerType.PointerExit, tooltip.Cancel);
        }
    }

    public void Render(UIContext context, MapTransitType visible, bool active)
    {
        root.gameObject.SetActive(active);
        if (!active)
        {
            tooltip.Cancel();
            return;
        }

        FactionTheme nextTheme = context.GetPlayerFactionTheme();
        if (theme != nextTheme)
        {
            theme = nextTheme;
            for (int i = 0; i < Items.Length; i++)
            {
                string path = PlanetSectorWindowProjector.GetOverlayImagePath(
                    theme,
                    Items[i].Icon,
                    false
                );
                Texture2D texture = context.GetAlphaTintedTexture(path, Color.white);
                RectInt bounds =
                    texture != null ? context.GetTextureContentBounds(texture) : default;
                UILayout.SetCroppedImage(icons[i], texture, bounds, new RectInt(3, 3, 8, 8));
            }
        }

        Color factionColor = theme.GetPrimaryColor();
        for (int i = 0; i < Items.Length; i++)
        {
            bool enabled = (visible & Items[i].Type) != 0;
            faces[i].color = enabled ? new Color32(46, 52, 54, 255) : new Color32(21, 23, 24, 255);
            labels[i].color = enabled ? Color.white : new Color32(110, 110, 110, 255);
            icons[i].color = enabled ? factionColor : new Color32(85, 85, 85, 255);
            indicators[i].color = enabled
                ? new Color32(197, 197, 175, 255)
                : new Color32(52, 52, 48, 255);
        }
    }

    public void Advance() => tooltip.Advance(Time.unscaledTime);

    public void Destroy() => tooltip.Destroy();

    private static Image CreateImage(string name, RectTransform parent, int x, int y, int w, int h)
    {
        Image image = new GameObject(
            name,
            typeof(RectTransform),
            typeof(Image)
        ).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.raycastTarget = false;
        UILayout.SetSourceRect(image.rectTransform, x, y, w, h);
        return image;
    }

    private static void AddEvent(EventTrigger trigger, EventTriggerType type, Action action)
    {
        EventTrigger.Entry entry = new() { eventID = type };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
    }
}
