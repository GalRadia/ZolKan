using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZolKan.Importer;

/// <summary>
/// The portal shared by most chains. The usernames are public and have no password: the law requires
/// the files to be open to everyone. Each instance needs its own HttpClient, because the login is a cookie.
/// </summary>
public partial class CerberusSource(HttpClient http, string chainId, string chainName, string username, Club? club = null)
    : ListedSource(http, chainId, chainName, club)
{
    private static readonly Uri Portal = new("https://url.publishedprices.co.il");

    protected override async Task<List<RemoteFile>> ListAsync(CancellationToken ct)
    {
        var token = Token(await Client.GetStringAsync(new Uri(Portal, "/login"), ct));
        await PostAsync("/login/user", new() { ["username"] = username, ["password"] = "", ["csrftoken"] = token }, ct);
        token = Token(await Client.GetStringAsync(new Uri(Portal, "/file"), ct));
        var json = await PostAsync("/file/json/dir",
            new() { ["iDisplayStart"] = "0", ["iDisplayLength"] = "100000", ["cd"] = "/", ["csrftoken"] = token }, ct);

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("aaData").EnumerateArray()
            .Select(row => row.GetProperty("fname").GetString()!)
            .Select(name => new RemoteFile(name, new Uri(Portal, "/file/d/" + Uri.EscapeDataString(name))))
            .ToList();
    }

    private async Task<string> PostAsync(string path, Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await Client.PostAsync(new Uri(Portal, path), new FormUrlEncodedContent(form), ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    private static string Token(string html) => CsrfToken().Match(html) is { Success: true } m
        ? m.Groups[1].Value
        : throw new InvalidDataException("The portal page has no CSRF token; its layout may have changed.");

    [GeneratedRegex("name=\"csrftoken\" content=\"([^\"]+)\"")]
    private static partial Regex CsrfToken();
}
