using CommunityToolkit.Mvvm.Messaging.Messages;
namespace SelfBI.Core.Messages
{
    public class TableChangedMessage : ValueChangedMessage<string>
    {
        public TableChangedMessage(string value) : base(value)
        { 
        }
    }
}
