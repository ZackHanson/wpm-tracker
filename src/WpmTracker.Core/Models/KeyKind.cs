namespace WpmTracker.Core.Models;

/// <summary>
/// Privacy-preserving classification of a physical keystroke.
/// No actual characters or key labels are ever recorded.
/// </summary>
public enum KeyKind
{
    /// <summary>Standalone modifiers, lock keys, media keys, etc.</summary>
    Ignore = 0,

    /// <summary>Letters (A-Z) and digits (0-9) that form words.</summary>
    Alphanumeric = 1,

    /// <summary>Typing punctuation (comma, period, apostrophe, quotes, etc.).</summary>
    Punctuation = 2,

    /// <summary>Whitespace separating words (Space, Enter, Tab).</summary>
    WordSeparator = 3,

    /// <summary>Backspace correction key.</summary>
    Backspace = 4,

    /// <summary>Shortcuts (Ctrl/Alt/Win combos), Escape, or navigation keys that interrupt continuous typing.</summary>
    Break = 5
}

public enum BurstEndReason
{
    IdlePause = 0,
    MouseClick = 1,
    NavigationOrShortcut = 2,
    ManualFlush = 3
}

public enum FilterReason
{
    TooFewWords = 0,
    MouseClick = 1,
    TooShortDuration = 2,
    UnrealisticSpeed = 3
}
