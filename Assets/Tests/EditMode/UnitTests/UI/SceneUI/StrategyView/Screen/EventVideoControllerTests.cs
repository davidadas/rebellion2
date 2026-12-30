using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game.Results;
using Rebellion.Gameplay;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Screen
{
    [TestFixture]
    public sealed class EventVideoControllerTests
    {
        private GameResultPipeline _pipeline;
        private EventVideoController _controller;
        private List<string> _videos;

        /// <summary>
        /// Creates an ordered result pipeline and captures requested videos.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            GameResultBus bus = new GameResultBus();
            _pipeline = new GameResultPipeline(() => bus, () => null);
            _videos = new List<string>();
            _controller = new EventVideoController(_pipeline, _videos.Add);
        }

        /// <summary>
        /// Detaches the result observer after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _controller.Dispose();
        }

        [Test]
        public void ProcessResults_SeveralVideoRequests_QueuesAuthoredOrder()
        {
            _pipeline.ProcessResults(
                new GameResult[]
                {
                    new VideoPlaybackRequestedResult { Path = "first.mp4" },
                    new DuelCompletedResult(),
                    new VideoPlaybackRequestedResult { Path = "second.mp4" },
                },
                false
            );

            CollectionAssert.AreEqual(new[] { "first.mp4", "second.mp4" }, _videos);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void ProcessResults_EmptyVideoPath_DoesNotQueueVideo(string path)
        {
            _pipeline.ProcessResults(
                new[] { new VideoPlaybackRequestedResult { Path = path } },
                false
            );

            Assert.That(_videos, Is.Empty);
        }

        [Test]
        public void Dispose_LaterVideoRequest_DoesNotQueueVideo()
        {
            _controller.Dispose();

            _pipeline.ProcessResults(
                new[] { new VideoPlaybackRequestedResult { Path = "ignored.mp4" } },
                false
            );

            Assert.That(_videos, Is.Empty);
        }
    }
}
