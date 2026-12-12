using System.IO;
using NUnit.Framework;
using Rebellion.Game.Messages;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.UI.Runtime.Themes
{
    [TestFixture]
    public class MessagesWindowThemeTests
    {
        [TestCase("StoryButton")]
        public void Deserialize_StoryButtonNames_RetainsCategoryArtwork(string element)
        {
            using StringReader reader = new(
                $"<MessagesWindowTheme><{element}><UpImagePath>story.png</UpImagePath></{element}></MessagesWindowTheme>"
            );

            MessagesWindowTheme theme = (MessagesWindowTheme)
                new GameSerializer(typeof(MessagesWindowTheme)).Deserialize(reader);

            Assert.AreEqual("story.png", theme.StoryButton.UpImagePath);
        }

        [Test]
        public void Deserialize_DeprecatedChatButton_RejectsTheTheme()
        {
            using StringReader reader = new(
                "<MessagesWindowTheme><ChatButton /></MessagesWindowTheme>"
            );

            Assert.Throws<System.InvalidOperationException>(() =>
                new GameSerializer(typeof(MessagesWindowTheme)).Deserialize(reader)
            );
        }

        [Test]
        public void GetDetailImagePath_MatchingKey_ReturnsConfiguredPath()
        {
            MessagesWindowTheme theme = new MessagesWindowTheme();
            theme.DetailImages.Add(
                new MessageDetailImageTheme
                {
                    Key = "mission_report",
                    ImagePath = "Art/HD/UI/Messages/mission_report",
                }
            );

            string path = theme.GetDetailImagePath("mission_report");

            Assert.AreEqual("Art/HD/UI/Messages/mission_report", path);
        }

        [Test]
        public void GetIconImagePath_MatchingType_ReturnsConfiguredPath()
        {
            MessagesWindowTheme theme = new MessagesWindowTheme();
            theme.Icons.Add(
                new MessageWindowIconTheme
                {
                    MessageType = MessageType.Fleet,
                    ImagePath = "Art/HD/UI/StrategyView/messages_fleet_selected",
                }
            );

            string path = theme.GetIconImagePath(MessageType.Fleet);

            Assert.AreEqual("Art/HD/UI/StrategyView/messages_fleet_selected", path);
        }

        [Test]
        public void GetNormalIconImagePath_WithoutNormalPath_FallsBackToSelectedPath()
        {
            MessagesWindowTheme theme = new MessagesWindowTheme();
            theme.Icons.Add(
                new MessageWindowIconTheme
                {
                    MessageType = MessageType.Fleet,
                    ImagePath = "Art/HD/UI/StrategyView/messages_fleet_selected",
                }
            );

            string path = theme.GetNormalIconImagePath(MessageType.Fleet);

            Assert.AreEqual("Art/HD/UI/StrategyView/messages_fleet_selected", path);
        }
    }
}
