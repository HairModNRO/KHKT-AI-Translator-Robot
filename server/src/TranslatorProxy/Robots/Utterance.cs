namespace TranslatorProxy.Robots;

public sealed record Utterance(
    string SourceLang,
    string TargetLang,
    string SourceText,
    string TranslatedText,
    DateTimeOffset CreatedAt,
    int AudioMs,
    string Status,
    string? Error);
