using System;

namespace Bitwarden.AutoType.Desktop;

/// <summary>A question over the window, before something that cannot be undone here.</summary>
/// <param name="Yes">The word on the button that does it.</param>
public sealed record ConfirmQuestion(string Title, string Text, string Yes, Action Run);
