using CommunityToolkit.Mvvm.Messaging.Messages;
namespace SelfBI.Core.Messages
{
    public class ChartTypeChangedMessage : ValueChangedMessage<string>
    {
        public Guid TargetId
        {
            get;
        }
        public ChartTypeChangedMessage(string value, Guid targetId) : base(value)
        {
            TargetId = targetId;
        }
    }
}
