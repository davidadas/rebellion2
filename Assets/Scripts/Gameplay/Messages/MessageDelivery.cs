using Rebellion.Game.Factions;
using Rebellion.Game.Messages;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Holds resolved message content and its transient delivery context.
    /// A supplied report receives the content only when delivery reaches this item.
    /// </summary>
    public sealed class MessageDelivery
    {
        public Faction Recipient { get; set; }
        public Message Message { get; set; }
        public Message ExistingMessage { get; set; }
        public AdvisorNotification AdvisorNotification { get; set; }
        public AdvisorNotificationType NotificationType { get; set; }
        public AdvisorSubjectNotification AdvisorSubjectNotification { get; set; }
        public string AdvisorSubjectTypeID { get; set; }
        public string SourceEventInstanceID { get; set; }
    }
}
