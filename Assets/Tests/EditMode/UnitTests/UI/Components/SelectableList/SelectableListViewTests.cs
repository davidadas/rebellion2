using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Rebellion.Tests.UI.Components.SelectableList
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class SelectableListViewTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/StrategyView/FinderWindow.prefab";

        private GameObject _rootObject;
        private ScrollAreaView _scrollArea;
        private FinderWindowRowView _rowTemplate;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _scrollArea = _rootObject.GetComponentsInChildren<ScrollAreaView>(true).Single();
            _rowTemplate = _rootObject
                .GetComponentsInChildren<FinderWindowRowView>(true)
                .Single(row => row.name == "RowTemplate");
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_rootObject);
        }

        [Test]
        public void Constructor_NullScrollArea_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new SelectableListView<FinderWindowRowView, FinderWindowRowRenderData>(
                    null,
                    _rowTemplate,
                    "FinderRow",
                    null,
                    null
                )
            );
        }

        [Test]
        public void Constructor_NullRowTemplate_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new SelectableListView<FinderWindowRowView, FinderWindowRowRenderData>(
                    _scrollArea,
                    null,
                    "FinderRow",
                    null,
                    null
                )
            );
        }

        [Test]
        public void Render_Rows_CreatesNamedViewsWithStableIndexesAndGeometry()
        {
            SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> list = CreateList();
            FinderWindowRowRenderData[] rows =
            {
                new FinderWindowRowRenderData("first", "First", false, Array.Empty<string>()),
                new FinderWindowRowRenderData("second", "Second", true, Array.Empty<string>()),
            };

            list.Render(rows, 50, 25, true, 25, RenderRow);

            FinderWindowRowView[] renderedRows = FindRenderedRows();
            Assert.AreEqual(2, renderedRows.Length);
            Assert.AreEqual("SelectableRow0", renderedRows[0].name);
            Assert.AreEqual("SelectableRow1", renderedRows[1].name);
            Assert.AreEqual(0, renderedRows[0].Index);
            Assert.AreEqual(1, renderedRows[1].Index);
            Assert.AreEqual(
                new RectInt(0, 25, Mathf.RoundToInt(_scrollArea.ViewportWidth), 25),
                GetSourceRect(renderedRows[1])
            );
        }

        [Test]
        public void Render_ShorterCollection_ReusesFirstRowAndHidesRemainingRows()
        {
            SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> list = CreateList();
            FinderWindowRowRenderData[] initialRows =
            {
                new FinderWindowRowRenderData("first", "First", false, Array.Empty<string>()),
                new FinderWindowRowRenderData("second", "Second", false, Array.Empty<string>()),
            };
            list.Render(initialRows, 50, 25, true, 25, RenderRow);
            FinderWindowRowView[] initialViews = FindRenderedRows();

            list.Render(
                new[]
                {
                    new FinderWindowRowRenderData(
                        "replacement",
                        "Replacement",
                        true,
                        Array.Empty<string>()
                    ),
                },
                25,
                25,
                false,
                25,
                RenderRow
            );

            Assert.AreSame(initialViews[0], FindRenderedRows()[0]);
            Assert.AreEqual("replacement", initialViews[0].RowId);
            Assert.IsFalse(initialViews[1].gameObject.activeSelf);
        }

        [Test]
        public void Render_NullCollection_HidesCachedRows()
        {
            SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> list = CreateList();
            list.Render(
                new[]
                {
                    new FinderWindowRowRenderData("first", "First", false, Array.Empty<string>()),
                },
                25,
                25,
                true,
                25,
                RenderRow
            );
            FinderWindowRowView row = FindRenderedRows().Single();

            list.Render(null, 0, 25, false, 25, RenderRow);

            Assert.IsFalse(row.gameObject.activeSelf);
        }

        [Test]
        public void Render_ViewportOnly_ReusesRowsAfterScrolling()
        {
            var list = CreateList(viewportOnly: true);
            FinderWindowRowRenderData[] rows = Enumerable
                .Range(0, 600)
                .Select(index => new FinderWindowRowRenderData(
                    index.ToString(),
                    $"Result {index}",
                    false,
                    Array.Empty<string>()
                ))
                .ToArray();

            list.Render(rows, 600 * 25, 25, true, 25, RenderRow);
            FinderWindowRowView first = list.Rows[0];
            Assert.LessOrEqual(
                list.Rows.Count,
                Mathf.CeilToInt(_scrollArea.ViewportHeight / 25) + 3
            );

            _scrollArea.VerticalNormalizedPosition = 0;

            Assert.AreSame(first, list.Rows[0]);
            FinderWindowRowView last = list.Rows.Single(row => row.Index == 599);
            Assert.AreEqual("599", last.RowId);
            Assert.AreEqual(599 * 25, GetSourceRect(last).y);
        }

        [Test]
        public void Render_MixedHeightsAfterScrolling_PlacesLastRowAtItsMeasuredOffset()
        {
            SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> list = CreateList(
                viewportOnly: true
            );
            FinderWindowRowRenderData[] rows = MeasuredRows();
            list.Render(rows, 25, true, data => data.Selected ? 12 : 25, RenderRow);
            _scrollArea.VerticalNormalizedPosition = 0;

            FinderWindowRowView last = list.Rows.Single(row => row.Index == rows.Length - 1);
            Assert.AreEqual(60 * 12 + 539 * 25, GetSourceRect(last).y);
        }

        [Test]
        public void Render_ScrollingInsideASection_PinsOnlyItsOwnHeading()
        {
            var list = CreateList(viewportOnly: true);
            RenderSections(list, MeasuredRows(), 25);

            const int sectionHeight = 12 + 9 * 25;
            _scrollArea.AlignContentTop(20 * sectionHeight + 108);
            var heading = list.Rows.Single(row => row.gameObject.activeSelf && row.Index == 200);
            Assert.AreEqual(20 * sectionHeight + 108, GetSourceRect(heading).y);
            _scrollArea.AlignContentTop(20 * sectionHeight + 110);
            Assert.AreEqual(20 * sectionHeight + 110, GetSourceRect(heading).y);
            Assert.That(
                heading.transform.GetSiblingIndex(),
                Is.EqualTo(heading.transform.parent.childCount - 1)
            );
            Assert.That(
                list.Rows.Count,
                Is.LessThanOrEqualTo(Mathf.CeilToInt(_scrollArea.ViewportHeight / 12) + 4)
            );
        }

        [Test]
        public void Render_NextSectionReachesPinnedHeading_PushesItOutWithoutOverlap()
        {
            var list = CreateList(viewportOnly: true);
            RenderSections(list, MeasuredRows(), 25);

            const int nextTop = 12 + 9 * 25;
            _scrollArea.AlignContentTop(nextTop - 5);
            RectInt first = GetSourceRect(
                list.Rows.Single(row => row.gameObject.activeSelf && row.Index == 0)
            );
            RectInt second = GetSourceRect(
                list.Rows.Single(row => row.gameObject.activeSelf && row.Index == 10)
            );
            Assert.That(first.yMax, Is.EqualTo(second.yMin));
            Assert.That(second.yMin, Is.EqualTo(nextTop));
            _scrollArea.AlignContentTop(nextTop + 10);
            Assert.That(
                GetSourceRect(
                    list.Rows.Single(row => row.gameObject.activeSelf && row.Index == 10)
                ).y,
                Is.EqualTo(nextTop + 10)
            );
        }

        [Test]
        public void Render_RevealingARowUnderThePinnedHeading_ShowsTheEntireRow()
        {
            var list = CreateList(viewportOnly: true);
            var rows = MeasuredRows();
            RenderSections(list, rows, 25);
            _scrollArea.AlignContentTop(112);

            RenderSections(list, rows, 25, reveal: 5);

            var heading = list.Rows.Single(row => row.gameObject.activeSelf && row.Index == 0);
            var target = list.Rows.Single(row => row.gameObject.activeSelf && row.Index == 5);
            Assert.That(
                GetSourceRect(heading).y,
                Is.EqualTo(_scrollArea.ContentRoot.anchoredPosition.y).Within(1)
            );
            Assert.That(GetSourceRect(target).y, Is.EqualTo(GetSourceRect(heading).yMax));
        }

        [Test]
        public void Render_PinnedHeadingDuringReflow_KeepsTheFirstExposedRowInPlace()
        {
            var list = CreateList(viewportOnly: true);
            var rows = MeasuredRows();
            RenderSections(list, rows, 24);
            _scrollArea.AlignContentTop(4 * 24 + 6);

            RenderSections(list, rows, 48);

            Assert.That(
                _scrollArea.ContentRoot.anchoredPosition.y,
                Is.EqualTo(4 * 48 + 12).Within(1)
            );
        }

        [Test]
        public void Render_ReflowBetweenSections_KeepsTheNextHeadingAtItsCurrentPosition()
        {
            var list = CreateList(viewportOnly: true);
            var rows = MeasuredRows();
            RenderSections(list, rows, 24);
            _scrollArea.AlignContentTop(12 + 9 * 24 - 6);

            RenderSections(list, rows, 48);

            var next = list.Rows.Single(row => row.gameObject.activeSelf && row.Index == 10);
            Assert.That(
                GetSourceRect(next).y - _scrollArea.ContentRoot.anchoredPosition.y,
                Is.EqualTo(6).Within(1)
            );
        }

        [Test]
        public void Render_ViewportCannotFitHeadingAndItem_LeavesTheHeadingInTheList()
        {
            var list = CreateList(viewportOnly: true);
            _scrollArea.SetLayout(
                Vector2.zero,
                new Vector2(280, 30),
                new Vector2(280, 0),
                new Vector2(18, 30)
            );
            RenderSections(list, MeasuredRows(), 25);

            _scrollArea.AlignContentTop(8);

            Assert.That(GetSourceRect(list.Rows[0]).y, Is.Zero);
        }

        [Test]
        public void Render_ChangedRowHeights_PreservesPartialRowAtTop()
        {
            SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> list = CreateList(
                viewportOnly: true
            );
            FinderWindowRowRenderData[] rows = MeasuredRows();
            list.Render(rows, 24, true, data => data.Selected ? 12 : 24, RenderRow);
            _scrollArea.AlignContentTop(20 * (12 + 9 * 24) + 12 + 6);

            list.Render(rows, 48, false, data => data.Selected ? 12 : 48, RenderRow);

            Assert.AreEqual(
                20 * (12 + 9 * 48) + 12 + 12,
                _scrollArea.ContentRoot.anchoredPosition.y,
                0.1f
            );
        }

        [TestCase(0)]
        [TestCase(500)]
        public void Render_ResponsiveScrollArea_UpdatesViewportOnce(int count)
        {
            ScrollAreaLayout layout = _scrollArea.gameObject.AddComponent<ScrollAreaLayout>();
            layout.Configure(_scrollArea);
            SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> list = CreateList(
                viewportOnly: true
            );
            int updates = 0;
            _scrollArea.ViewportChanged += () => updates++;

            list.Render(MeasuredRows().Take(count).ToArray(), count * 25, 25, true, 25, RenderRow);

            Assert.AreEqual(1, updates);
        }

        [Test]
        public void Hide_RenderedRows_HidesEveryCachedView()
        {
            SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> list = CreateList();
            list.Render(
                new[]
                {
                    new FinderWindowRowRenderData("first", "First", false, Array.Empty<string>()),
                },
                25,
                25,
                true,
                25,
                RenderRow
            );
            FinderWindowRowView row = FindRenderedRows().Single();

            list.Hide();

            Assert.IsFalse(row.gameObject.activeSelf);
        }

        [Test]
        public void Clear_RenderedRow_DetachesSelectionCallback()
        {
            int selectionCount = 0;
            SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> list = CreateList(
                (_, _) => selectionCount++
            );
            list.Render(
                new[]
                {
                    new FinderWindowRowRenderData("first", "First", false, Array.Empty<string>()),
                },
                25,
                25,
                true,
                25,
                RenderRow
            );
            FinderWindowRowView row = FindRenderedRows().Single();
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
            };

            list.Clear();
            row.OnPointerDown(eventData);

            Assert.AreEqual(0, selectionCount);
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(true, false)]
        public void Navigate_PagingAcrossShorterRows_MovesByWholeRows(bool viewportOnly, bool down)
        {
            int selected = -1;
            var list = CreateList((row, _) => selected = row.Index, viewportOnly);
            _scrollArea.SetLayout(
                Vector2.zero,
                new Vector2(280, 94),
                new Vector2(280, 0),
                new Vector2(18, 94)
            );
            // The four rows from 8 to 12 span 87 pixels, including the 12-pixel heading.
            RenderSections(list, MeasuredRows(), 25, reveal: down ? 8 : 12);

            list.Navigate(down ? ListNavigation.PageDown : ListNavigation.PageUp);

            Assert.That(selected, Is.EqualTo(down ? 12 : 8));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Navigate_PagesAndEnds_MoveTheSelectionAndRevealItsRow(bool viewportOnly)
        {
            EventSystem previous = EventSystem.current;
            var host = new GameObject("List input events", typeof(EditModeEventSystem));
            EventSystem events = host.GetComponent<EventSystem>();
            EventSystem.current = events;
            try
            {
                const int pitch = 25;
                int selected = -1;
                var list = CreateList((row, _) => selected = row.Index, viewportOnly);
                var data = Enumerable
                    .Range(0, 100)
                    .Select(i => new FinderWindowRowRenderData(
                        i.ToString(),
                        $"Result {i}",
                        i == 2,
                        Array.Empty<string>()
                    ))
                    .ToArray();
                list.Render(
                    data,
                    data.Length * pitch,
                    pitch,
                    true,
                    pitch,
                    RenderRow,
                    (row, _) => row.Selected
                );
                int page = Mathf.FloorToInt(_scrollArea.ViewportHeight / pitch);
                Assert.Greater(page, 1);

                void Move(ListNavigation movement, int expected)
                {
                    list.Navigate(movement);
                    Assert.AreEqual(expected, selected);
                    var target =
                        events.currentSelectedGameObject.GetComponent<FinderWindowRowView>();
                    Assert.AreEqual(expected, target.Index);
                    float top = expected * pitch - _scrollArea.ContentRoot.anchoredPosition.y;
                    Assert.GreaterOrEqual(top, -0.01f);
                    Assert.LessOrEqual(top + pitch, _scrollArea.ViewportHeight + 0.01f);
                }

                Move(ListNavigation.PageDown, 2 + page);
                Move(ListNavigation.PageUp, 2);
                Move(ListNavigation.PageUp, 0);
                Move(ListNavigation.Last, data.Length - 1);
                Move(ListNavigation.PageUp, data.Length - 1 - page);
                Move(ListNavigation.First, 0);
                list.Hide();
                list.Navigate(ListNavigation.Last);
                Assert.AreEqual(0, selected);
                list.Clear();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [Test]
        public void Render_ScrolledPastFocusedRow_ArrowKeySelectsNextItem()
        {
            EventSystem previous = EventSystem.current;
            var host = new GameObject("List input events", typeof(EditModeEventSystem));
            EventSystem events = host.GetComponent<EventSystem>();
            EventSystem.current = events;
            try
            {
                string selected = null;
                var list = CreateList((row, _) => selected = row.RowId, viewportOnly: true);
                var data = Enumerable
                    .Range(0, 100)
                    .Select(i => new FinderWindowRowRenderData(
                        i.ToString(),
                        $"Result {i}",
                        false,
                        Array.Empty<string>()
                    ))
                    .ToArray();
                list.Render(data, data.Length * 25, 25, true, 25, RenderRow);
                list.Rows[0]
                    .OnPointerDown(
                        new PointerEventData(events) { button = PointerEventData.InputButton.Left }
                    );
                Assert.AreEqual("0", selected);
                Assert.AreSame(list.Rows[0].gameObject, events.currentSelectedGameObject);
                _scrollArea.VerticalNormalizedPosition = 0f;

                ExecuteEvents.Execute(
                    events.currentSelectedGameObject,
                    new AxisEventData(events) { moveDir = MoveDirection.Down },
                    ExecuteEvents.moveHandler
                );

                Assert.AreEqual(
                    "1",
                    selected,
                    "The arrow key should still advance the list selection after scrolling."
                );
                list.Clear();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_ScrollDuringDisclosureInput_PreservesItsBranch(bool keyboardSubmit)
        {
            EventSystem previous = EventSystem.current;
            var host = new GameObject("List input events", typeof(EditModeEventSystem));
            EventSystem events = host.GetComponent<EventSystem>();
            EventSystem.current = events;
            GameObject editor = UIComponentTestHelper.InstantiatePrefab(
                "Assets/Prefabs/UI/ContentPackEditor/ContentPackEditorRoot.prefab"
            );
            try
            {
                var template = editor
                    .GetComponentsInChildren<ContentEditorRecordRowView>(true)
                    .Single(item => item.name == "RecordTemplate");
                var list = new SelectableListView<
                    ContentEditorRecordRowView,
                    ContentEditorTreeNode
                >(_scrollArea, template, "BranchRow", null, null, viewportOnly: true);
                string toggled = null;
                var data = Enumerable
                    .Range(0, 100)
                    .Select(i =>
                    {
                        var node = new ContentEditorTreeNode("branch-" + i, "Branch " + i, 0);
                        node.Children.Add(new ContentEditorTreeNode("child-" + i, "Child " + i, 1));
                        return node;
                    })
                    .ToArray();
                list.Render(
                    data,
                    data.Length * 36,
                    36,
                    true,
                    36,
                    (row, node, index) =>
                        row.Render(
                            node,
                            index,
                            false,
                            true,
                            null,
                            expanded => toggled = expanded.Key
                        )
                );
                float maxOffset = data.Length * 36 - _scrollArea.ViewportHeight;
                _scrollArea.VerticalNormalizedPosition = 1f - 72.25f / maxOffset;
                var pressedRow = list.Rows.Single(row => row.Index == 3);
                var button = pressedRow.GetComponentInChildren<UnityEngine.UI.Button>();
                string pressedKey = pressedRow.Node.Key;
                float pressedTop =
                    UILayout.GetSourceRect(pressedRow.transform as RectTransform).y
                    - _scrollArea.ContentRoot.anchoredPosition.y;
                var pointer = new PointerEventData(events)
                {
                    button = PointerEventData.InputButton.Left,
                };
                button.OnPointerDown(pointer);
                Assert.AreSame(button.gameObject, events.currentSelectedGameObject);
                if (keyboardSubmit)
                {
                    button.OnPointerUp(pointer);
                    button.OnPointerClick(pointer);
                    Assert.AreEqual(pressedKey, toggled);
                    toggled = null;
                }

                _scrollArea.VerticalNormalizedPosition = 1f - 108.25f / maxOffset;

                if (keyboardSubmit)
                    ExecuteEvents.Execute(
                        events.currentSelectedGameObject,
                        new BaseEventData(events),
                        ExecuteEvents.submitHandler
                    );
                else
                {
                    button.OnPointerUp(pointer);
                    float releasedTop =
                        UILayout.GetSourceRect(pressedRow.transform as RectTransform).y
                        - _scrollArea.ContentRoot.anchoredPosition.y;
                    if (Mathf.Abs(pressedTop - releasedTop) < 0.5f)
                        button.OnPointerClick(pointer);
                }

                if (keyboardSubmit)
                    Assert.AreEqual(pressedKey, toggled);
                else
                    Assert.IsNull(toggled);
                list.Clear();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(editor);
                UnityEngine.Object.DestroyImmediate(host);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [Test]
        public void Render_DestroyedFocusTarget_RefreshesVisibleRows()
        {
            EventSystem previous = EventSystem.current;
            var host = new GameObject("List input events", typeof(EditModeEventSystem));
            EventSystem events = host.GetComponent<EventSystem>();
            EventSystem.current = events;
            try
            {
                var list = CreateList(viewportOnly: true);
                var data = Enumerable
                    .Range(0, 100)
                    .Select(i => new FinderWindowRowRenderData(
                        i.ToString(),
                        $"Result {i}",
                        false,
                        Array.Empty<string>()
                    ))
                    .ToArray();
                list.Render(data, data.Length * 25, 25, true, 25, RenderRow);
                var transient = new GameObject("Dismissed focus target");
                events.SetSelectedGameObject(transient);
                UnityEngine.Object.DestroyImmediate(transient);
                Assert.IsTrue(events.currentSelectedGameObject == null);
                Assert.IsFalse(ReferenceEquals(events.currentSelectedGameObject, null));

                Assert.DoesNotThrow(() => _scrollArea.VerticalNormalizedPosition = 0f);
                Assert.IsTrue(list.Rows.Any(row => row.Index == 99));
                list.Clear();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [ExecuteAlways]
        private sealed class EditModeEventSystem : EventSystem { }

        /// <summary>
        /// Renders the measured fixture with a 12-pixel heading every ten rows.
        /// </summary>
        /// <param name="list">The virtualized list under test.</param>
        /// <param name="rows">The fixture's section headings and items.</param>
        /// <param name="height">Height of each ordinary item.</param>
        /// <param name="reveal">An optional index to scroll into view.</param>
        private static void RenderSections(
            SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> list,
            FinderWindowRowRenderData[] rows,
            int height,
            int? reveal = null
        ) =>
            list.Render(
                rows,
                height,
                false,
                row => row.Selected ? 12 : height,
                RenderRow,
                reveal.HasValue ? (_, index) => index == reveal.Value : null,
                isHeader: row => row.Selected
            );

        /// <summary>
        /// Supplies ten-row groups with a distinct height on the first row.
        /// </summary>
        /// <returns>A list long enough to scroll beyond the pooled views.</returns>
        private static FinderWindowRowRenderData[] MeasuredRows() =>
            Enumerable
                .Range(0, 600)
                .Select(index => new FinderWindowRowRenderData(
                    index.ToString(),
                    $"Result {index}",
                    index % 10 == 0,
                    Array.Empty<string>()
                ))
                .ToArray();

        /// <summary>
        /// Creates list.
        /// </summary>
        /// <param name="rowSelected">The row selected.</param>
        /// <param name="viewportOnly">Whether to limit instantiation to the visible range.</param>
        /// <returns>The created list.</returns>
        private SelectableListView<FinderWindowRowView, FinderWindowRowRenderData> CreateList(
            Action<FinderWindowRowView, PointerEventData> rowSelected = null,
            bool viewportOnly = false
        )
        {
            return new SelectableListView<FinderWindowRowView, FinderWindowRowRenderData>(
                _scrollArea,
                _rowTemplate,
                "SelectableRow",
                rowSelected,
                null,
                viewportOnly: viewportOnly
            );
        }

        /// <summary>
        /// Finds rendered rows.
        /// </summary>
        /// <returns>The matching rendered rows.</returns>
        private FinderWindowRowView[] FindRenderedRows()
        {
            return _rootObject
                .GetComponentsInChildren<FinderWindowRowView>(true)
                .Where(row => row.name.StartsWith("SelectableRow", StringComparison.Ordinal))
                .OrderBy(row => row.Index)
                .ToArray();
        }

        /// <summary>
        /// Gets source rect.
        /// </summary>
        /// <param name="row">The row.</param>
        /// <returns>The requested source rect.</returns>
        private static RectInt GetSourceRect(FinderWindowRowView row)
        {
            return UILayout.GetSourceRect(row.transform as RectTransform);
        }

        /// <summary>
        /// Renders row.
        /// </summary>
        /// <param name="row">The row.</param>
        /// <param name="data">The data.</param>
        /// <param name="index">The index.</param>
        private static void RenderRow(
            FinderWindowRowView row,
            FinderWindowRowRenderData data,
            int index
        )
        {
            row.Render(index, data, 25);
        }
    }
}
