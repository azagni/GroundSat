// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Messaggio APRS o testo semplice dentro una trama AX.25 UI. Via satellite non c'è collegamento: ogni trama parte da sola e il
/// digipeater la ripete; la conferma che è passata è la propria trama riascoltata.
/// </summary>
/// <param name="To">Destinatario del messaggio; "" per posizioni, telemetria e simili.</param>
/// <param name="Repeater">Ultimo digipeater che l'ha ripetuta; "" se ricevuta diretta.</param>
/// <param name="Id">Numero del messaggio, se chiede conferma.</param>
public sealed partial record AprsMessage(string From, string To, string Text, string Repeater, string Id)
{
    /// <summary>Destinazione AX.25 dei programmi sperimentali (APZ…).</summary>
    public const string ToCall = "APZGST";
    public const int MaxText = 67;

    [GeneratedRegex(@"^(?=[A-Z0-9]*\d)[A-Z0-9]{3,6}(-([1-9]|1[0-5]))?$")]
    private static partial Regex CallRx();
    [GeneratedRegex(@"(?<![A-Z0-9])([A-R]{2}[0-9]{2}([A-X]{2})?)(?![A-Z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex GridRx();
    [GeneratedRegex(@"^[A-Z0-9]{1,6}(-([1-9]|1[0-5]))?$")]
    private static partial Regex AddressRx();

    public static bool ValidCall(string call) => CallRx().IsMatch(call);
    public static string BaseCall(string call) => call.Split('-')[0];

    /// <summary>Locatore nominato nel testo ("" se non c'è).</summary>
    public string Grid => GridRx().Match(Text) is { Success: true } m ? m.Value[..4].ToUpperInvariant() + m.Value[4..].ToLowerInvariant() : "";

    public bool IsCq => To == "CQ" || To.Length == 0 && Text.StartsWith("CQ ", StringComparison.OrdinalIgnoreCase);

    /// <summary>Legge una trama con la FCS; null se non è una trama UI.</summary>
    public static AprsMessage? Parse(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < Ax25.MinFrame) return null;
        var body = frame[..^2];
        if (!Ax25.TryParse(body, out string src, out string dst, out var path, out int ctrl, out _, out int at) || (ctrl & 0xEF) != 0x03) return null;
        var sb = new StringBuilder();
        foreach (byte b in body[at..])
            if (b is >= 0x20 and < 0x7F) sb.Append((char)b);
            else if (b is not (0x0D or 0x0A or 0)) sb.Append($"<{b:X2}>");
        string info = sb.ToString();
        string rep = path.LastOrDefault(p => p.EndsWith('*'))?.TrimEnd('*') ?? "";
        if (info.Length >= 11 && info[0] == ':' && info[10] == ':')
        {
            string text = info[11..], id = "";
            int brace = text.LastIndexOf('{');
            if (brace >= 0 && text.Length - brace is >= 2 and <= 6) { id = text[(brace + 1)..]; text = text[..brace]; }
            return new(src, info[1..10].Trim().ToUpperInvariant(), text, rep, id);
        }
        // testo semplice: il destinatario è la destinazione AX.25, se non è la sigla di un programma o un alias
        bool person = dst == "CQ" || ValidCall(dst) && !dst.StartsWith("AP", StringComparison.Ordinal);
        bool plain = info.Length > 0 && (char.IsLetterOrDigit(info[0]) || info[0] == ' ');
        return new(src, person && plain ? dst : "", info, rep, "");
    }

    /// <summary>Solo ASCII stampabile, senza accenti né i caratteri che l'APRS riserva; al più <see cref="MaxText"/>.</summary>
    public static string Clean(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            else if (c is '’' or '‘') sb.Append('\'');
            else if (c is >= ' ' and < '\x7F' and not ('|' or '~' or '{')) sb.Append(c);
        string s = sb.ToString().Trim();
        return s.Length > MaxText ? s[..MaxText].TrimEnd() : s;
    }

    /// <summary>Percorso scritto a mano («ARISS», «DP0SNX», «WIDE1-1,WIDE2-1»); null se non è valido.</summary>
    public static string[]? Path(string via)
    {
        var p = via.ToUpperInvariant().Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        return p.Length <= 8 && p.All(a => AddressRx().IsMatch(a)) ? p : null;
    }

    /// <summary>Trama (con la FCS) per un messaggio, in formato APRS o come testo semplice.</summary>
    public static byte[] Build(string from, string to, string text, IEnumerable<string> via, bool aprs = true) => aprs
        ? Ax25.BuildUi(from, ToCall, via, $":{to,-9}:{Clean(text)}")
        : Ax25.BuildUi(from, to, via, Clean(text));

    /// <summary>Trama di posizione, con il simbolo della casa.</summary>
    public static byte[] BuildPosition(string from, double latDeg, double lonDeg, string comment, IEnumerable<string> via)
    {
        static string Dm(double v, int digits)
        {
            long h = (long)Math.Round(Math.Abs(v) * 6000);               // centesimi di primo
            return string.Create(CultureInfo.InvariantCulture, $"{(h / 6000).ToString(new string('0', digits), CultureInfo.InvariantCulture)}{h % 6000 / 100.0:00.00}");
        }
        return Ax25.BuildUi(from, ToCall, via, $"!{Dm(latDeg, 2)}{(latDeg < 0 ? 'S' : 'N')}/{Dm(lonDeg, 3)}{(lonDeg < 0 ? 'W' : 'E')}-{Clean(comment)}");
    }
}
