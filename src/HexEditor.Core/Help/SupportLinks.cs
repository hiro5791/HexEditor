using System.Text.RegularExpressions;

namespace HexEditor.Core.Help;

/// <summary>寄付を受け付けるサービス (09 の UI-40 の仕様 6)。並び順はダイアログに出す順。</summary>
public enum SupportService
{
    GitHubSponsors,
    KoFi,
    PayPal,
}

/// <summary>寄付のページ 1 つ。</summary>
public sealed record SupportLink(SupportService Service, Uri Url);

/// <summary>
/// 「開発を支援する」で開く寄付のページ (09 の UI-40 の仕様 6〜8)。受け取りのアカウント名は下の定数で持ち、空のサービスは出さない。
/// アプリはページを開くだけで、決済の情報は扱わない。
/// </summary>
public static partial class SupportLinks
{
    /// <summary>GitHub Sponsors のアカウント (https://github.com/sponsors/&lt;名前&gt;)。空なら出さない。</summary>
    public const string GitHubSponsorsAccount = "hiro5791";

    /// <summary>Ko-fi のアカウント (https://ko-fi.com/&lt;名前&gt;)。空なら出さない。</summary>
    public const string KoFiAccount = "hiro5791";

    /// <summary>PayPal.Me のアカウント (https://www.paypal.com/paypalme/&lt;名前&gt;)。空なら出さない。</summary>
    public const string PayPalMeAccount = "";

    /// <summary>このビルドで出す寄付のページ。少なくとも 1 つあること (仕様 6。Core のテストで確かめる)。</summary>
    public static IReadOnlyList<SupportLink> Available { get; } = Build(GitHubSponsorsAccount, KoFiAccount, PayPalMeAccount);

    /// <summary>アカウント名から寄付のページを作る。空・使えない文字を含む名前のサービスは出さない。</summary>
    public static IReadOnlyList<SupportLink> Build(string? gitHubSponsors, string? koFi, string? payPalMe)
    {
        var links = new List<SupportLink>(3);
        Add(SupportService.GitHubSponsors, gitHubSponsors, "https://github.com/sponsors/");
        Add(SupportService.KoFi, koFi, "https://ko-fi.com/");
        Add(SupportService.PayPal, payPalMe, "https://www.paypal.com/paypalme/");
        return links;

        void Add(SupportService service, string? account, string prefix)
        {
            if (account is not null && AccountPattern().IsMatch(account))
            {
                links.Add(new SupportLink(service, new Uri(prefix + account)));
            }
        }
    }

    // 3 つのサービスのアカウント名に使える文字 (英数字、-、_)。URL の区切りやクエリを入れさせない。
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex AccountPattern();
}
