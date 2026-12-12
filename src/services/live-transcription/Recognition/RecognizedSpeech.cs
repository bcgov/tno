namespace TNO.Services.LiveTranscription.Recognition;

/// <summary>
/// RecognizedSpeech record, text a speech recognizer produced.
/// </summary>
/// <param name="Text">The text.</param>
/// <param name="OffsetMs">Where the speech starts in the audio pushed to the recognizer.</param>
/// <param name="DurationMs">How long the speech lasts.</param>
/// <param name="Confidence">The recognizer's confidence, when it reports one.</param>
public record RecognizedSpeech(string Text, long OffsetMs, long DurationMs, float? Confidence);
