using System.Text;
using RuntimeKnowledge.Impact.Json;

namespace RuntimeKnowledge.Impact.Engine;

internal sealed class ImpactLeadMatcher
{
    private readonly string _phrase;
    private readonly HashSet<string> _terms;
    private readonly int[] _prefix;
    private readonly int _longestTerm;

    public ImpactLeadMatcher(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) throw new ImpactException("query or exact IRI is required");
        _phrase = EcmaText.ToLower(query.Trim());
        _terms = EcmaText.Tokens(_phrase).ToHashSet(StringComparer.Ordinal);
        _longestTerm = _terms.Count == 0 ? 0 : _terms.Max(term => term.Length);
        _prefix = new int[_phrase.Length];
        for (int index = 1, previous = 0; index < _phrase.Length; index++)
        {
            while (previous > 0 && _phrase[previous] != _phrase[index]) previous = _prefix[previous - 1];
            if (_phrase[previous] == _phrase[index]) previous++;
            _prefix[index] = previous;
        }
    }

    public int? Rank(string text)
    {
        var lower = EcmaText.ToLower(text);
        if (lower.Contains(_phrase, StringComparison.Ordinal)) return 1;
        return EcmaText.Tokens(lower).Any(_terms.Contains) ? 2 : null;
    }

    public async Task<int?> RankPartsAsync(IAsyncEnumerable<string> parts, CancellationToken token)
    {
        var phraseIndex = 0;
        var word = new StringBuilder();
        var wordTooLong = false;
        var tokenMatch = false;

        await foreach (var part in parts.WithCancellation(token))
        {
            foreach (var value in part)
            {
                while (phraseIndex > 0 && _phrase[phraseIndex] != value) phraseIndex = _prefix[phraseIndex - 1];
                if (_phrase[phraseIndex] == value && ++phraseIndex == _phrase.Length) return 1;
            }
            if (tokenMatch || _longestTerm == 0) continue;
            foreach (var rune in part.EnumerateRunes())
            {
                if (!Rune.IsLetter(rune) && !Rune.IsNumber(rune))
                {
                    if (MatchesWord())
                    {
                        tokenMatch = true;
                        break;
                    }
                    word.Clear();
                    wordTooLong = false;
                }
                else if (!wordTooLong)
                {
                    if (word.Length + rune.Utf16SequenceLength > _longestTerm) wordTooLong = true;
                    else word.Append(rune.ToString());
                }
            }
        }
        return tokenMatch || MatchesWord() ? 2 : null;

        bool MatchesWord() => !wordTooLong && word.Length > 0 && _terms.Contains(word.ToString());
    }
}
