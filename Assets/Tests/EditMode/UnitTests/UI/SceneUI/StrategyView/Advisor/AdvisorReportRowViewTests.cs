using System;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Advisor
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class AdvisorReportRowViewTests
    {
        private const string _prefabPath =
            "Assets/Prefabs/UI/StrategyView/AdvisorReportWindow.prefab";

        private GameObject _rootObject;
        private Texture2D _texture;
        private AdvisorReportRowView _view;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _view = _rootObject
                .GetComponentsInChildren<AdvisorReportRowView>(true)
                .Single(row => row.name == "OverviewRowTemplate");
            _texture = new Texture2D(48, 48);
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_texture);
            UnityEngine.Object.DestroyImmediate(_rootObject);
        }

        [Test]
        public void Render_NullData_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _view.Render(null));
        }

        [Test]
        public void Render_Data_AppliesTextureTextAndVisibility()
        {
            AdvisorReportRowRenderData data = new AdvisorReportRowRenderData(
                _texture,
                "Primary",
                "Secondary"
            );

            _view.Render(data);

            RawImage image = FindComponent<RawImage>("Image");
            Assert.AreSame(_texture, image.texture);
            Assert.AreEqual("Primary", FindComponent<TextMeshProUGUI>("PrimaryTextField").text);
            Assert.AreEqual("Secondary", FindComponent<TextMeshProUGUI>("SecondaryTextField").text);
            Assert.IsTrue(_view.gameObject.activeSelf);
        }

        [TestCase("OverviewRowTemplate", "SecondaryTextField")]
        [TestCase("ObjectiveRowTemplate", "PrimaryTextField")]
        public void SetAvailableWidth_ReportWidthChanges_ResizesOnlyTheFinalColumn(
            string template,
            string finalColumn
        )
        {
            _view = _rootObject
                .GetComponentsInChildren<AdvisorReportRowView>(true)
                .Single(row => row.name == template);
            RectTransform primary = FindComponent<TextMeshProUGUI>(
                "PrimaryTextField"
            ).rectTransform;
            RectTransform final = FindComponent<TextMeshProUGUI>(finalColumn).rectTransform;
            RectInt authoredPrimary = UILayout.GetSourceRect(primary);
            RectInt authoredFinal = UILayout.GetSourceRect(final);
            float authoredWidth = ((RectTransform)_view.transform).rect.width;

            _view.SetAvailableWidth(authoredWidth + 52);

            if (primary != final)
                Assert.AreEqual(authoredPrimary, UILayout.GetSourceRect(primary));
            Assert.AreEqual(authoredFinal.width + 52, final.rect.width);

            _view.SetAvailableWidth(1);
            _view.SetAvailableWidth(authoredWidth);

            Assert.AreEqual(authoredPrimary, UILayout.GetSourceRect(primary));
            Assert.AreEqual(authoredFinal, UILayout.GetSourceRect(final));
        }

        /// <summary>
        /// Finds component.
        /// </summary>
        /// <param name="objectName">The object name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The matching component.</returns>
        private T FindComponent<T>(string objectName)
            where T : Component
        {
            return _view
                .GetComponentsInChildren<T>(true)
                .Single(component => component.name == objectName);
        }
    }
}
