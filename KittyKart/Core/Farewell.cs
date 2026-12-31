using System;
using System.Text.Json;

namespace KittyKart.Core;

/// <summary>A shared list you've left, until the server knows. Saved, so it survives being offline or closing the game.</summary>
[Serializable]
public sealed class Goodbye
{
    public SharedListSettings List { get; set; } = new();

    /// <summary>End the list for everybody instead of only leaving it.</summary>
    public bool End { get; set; }
}

/// <summary>Tells the server you've left, however long it takes to reach it. Finished crafts it hasn't heard about go first.</summary>
/// <param name="link">Has to stay away once the server says goodbye, or it would join the list again.</param>
public sealed class Farewell(Goodbye goodbye, IShareLink link) : IDisposable
{
    private bool said;

    public Goodbye Goodbye => goodbye;
    public bool Done { get; private set; }

    public void Tick()
    {
        while (!this.Done && link.TryReceive(out var next))
        {
            if (next.Text != null) this.Handle(next.Text);
            else if (this.said && ShareLink.SaidGoodbye(next.CloseCode)) this.Done = true;
            else this.said = false;
        }
    }

    public void Dispose() => link.Dispose();

    private void Handle(string text)
    {
        string? type, code = null;
        try
        {
            using var message = JsonDocument.Parse(text);
            type = message.RootElement.GetProperty("t").GetString();
            if (type == "error") code = message.RootElement.GetProperty("code").GetString();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or System.Collections.Generic.KeyNotFoundException)
        {
            return; // Something a newer server says.
        }

        if (type == "state")
        {
            foreach (var craft in goodbye.List.Unsent) link.Send(SharedList.Made(craft));
            link.Send(goodbye.End ? """{"t":"close"}""" : """{"t":"leave"}""");
            this.said = true;
        }
        else if (code != null && SharedList.Final.Contains(code))
        {
            this.Done = true; // The list is gone, or we aren't on it any more.
        }
        else if (code == "invalid" && goodbye.End && this.said)
        {
            // Somebody else became the owner while we were away.
            goodbye.End = false;
            link.Send("""{"t":"leave"}""");
        }
    }
}
