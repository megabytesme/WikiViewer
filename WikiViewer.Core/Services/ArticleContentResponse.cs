using System;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using WikiViewer.Core.Models;

namespace WikiViewer.Core.Services
{
    public static class ArticleContentResponse
    {
        private static readonly Regex HtmlTag = new Regex(
            @"<\s*/?\s*[a-zA-Z][a-zA-Z0-9:-]*(?:\s|/?>)", RegexOptions.Compiled);
        private static readonly Regex EncodedHtmlTag = new Regex(
            @"(?:&lt;|&amp;lt;)\s*/?\s*[a-zA-Z][a-zA-Z0-9:-]*(?:\s|/?(?:&gt;|&amp;gt;))",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string BuildUrl(string endpoint, string title) => endpoint +
            "?action=parse&page=" + Uri.EscapeDataString(title) +
            "&prop=text%7Cwikitext%7Crevid%7Cheadhtml%7Cmodules%7Cjsconfigvars&format=json&disableeditsection=true";

        public static string NormalizeHtmlContent(string html)
        {
            if (string.IsNullOrEmpty(html) || HtmlTag.IsMatch(html) || !EncodedHtmlTag.IsMatch(html))
                return html;

            // Some resolver-backed API responses HTML-encode the entire parse.text value. Decode
            // only when it contains no real tags already, preserving normal article entities.
            for (int i = 0; i < 2 && !HtmlTag.IsMatch(html) && EncodedHtmlTag.IsMatch(html); i++)
            {
                string decoded = WebUtility.HtmlDecode(html);
                if (decoded == html) break;
                html = decoded;
            }
            return html;
        }

        public static ArticleContent Parse(string json, string requestedTitle)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new InvalidOperationException("The wiki returned an empty article response.");
            var response = JObject.Parse(json);
            if (response["error"] != null)
                throw new InvalidOperationException((string)response["error"]["info"] ?? "The wiki could not parse this article.");
            var parsed = response["parse"];
            var html = NormalizeHtmlContent(ReadText(parsed?["text"]));
            if (html == null) throw new InvalidOperationException("The wiki response did not contain article HTML.");
            return new ArticleContent
            {
                NativeFormatVersion = ArticleContent.CurrentNativeFormatVersion,
                Title = (string)parsed["title"] ?? requestedTitle,
                RevisionId = (long?)parsed["revid"] ?? 0,
                HtmlContent = html,
                RawWikitext = ReadText(parsed["wikitext"]),
                HeadHtml = ReadText(parsed["headhtml"]),
                StyleModules = (parsed["modules"] ?? new JArray()).Concat(parsed["modulestyles"] ?? new JArray())
                    .Select(token => (string)token).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal).ToList()
            };
        }

        private static string ReadText(JToken token) => token is JObject ? (string)token["*"] : (string)token;
    }
}
