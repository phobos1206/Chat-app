namespace SimpleChatClient;

/// <summary>One row of the sidebar (a conversation with one other user).</summary>
public sealed class ConvItem
{
    public int Id;
    public string Username = "";
    public bool Online;
    public int Unread;
    public string LastTime = "";
    public string LastMessage = "";
}

/// <summary>One chat bubble.</summary>
public sealed class MsgItem
{
    public int Id;
    public string Sender = "";
    public string Content = "";
    public string Time = "";
    public bool Mine;
    internal Rectangle Bubble;   // layout, filled by MessageView
    internal Size TextSize;
}
