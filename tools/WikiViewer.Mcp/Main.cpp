#include "WikiStore.h"
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Foundation.Metadata.h>

#include <fcntl.h>
#include <io.h>
#include <iostream>
#include <limits>
#include <stdexcept>
#include <string_view>
#include <vector>

using namespace winrt;
using namespace wiki::json;

namespace
{
    constexpr size_t maxRequest = 1024 * 1024;
    constexpr std::wstring_view latestVersion = L"2025-11-25";

    JsonObject Tools()
    {
        return JsonObject::Parse(LR"({
            "tools": [
                {
                    "name": "wiki_status",
                    "description": "Read WikiViewer's local state summary, configured wiki count, favourites count, and cached article count.",
                    "annotations": {"readOnlyHint": true, "openWorldHint": false},
                    "inputSchema": {"type": "object", "properties": {}, "additionalProperties": false}
                },
                {
                    "name": "wiki_list_wikis",
                    "description": "List all MediaWiki sites configured in WikiViewer.",
                    "annotations": {"readOnlyHint": true, "openWorldHint": false},
                    "inputSchema": {"type": "object", "properties": {}, "additionalProperties": false}
                },
                {
                    "name": "wiki_list_favourites",
                    "description": "List saved favourite articles in WikiViewer, optionally filtered by wiki ID.",
                    "annotations": {"readOnlyHint": true, "openWorldHint": false},
                    "inputSchema": {
                        "type": "object",
                        "properties": {
                            "wikiId": {"type": "string", "description": "Optional wiki GUID to filter favourites."}
                        },
                        "additionalProperties": false
                    }
                },
                {
                    "name": "wiki_list_cached",
                    "description": "List offline cached articles stored in WikiViewer.",
                    "annotations": {"readOnlyHint": true, "openWorldHint": false},
                    "inputSchema": {
                        "type": "object",
                        "properties": {
                            "wikiId": {"type": "string", "description": "Optional wiki GUID to filter cached articles."},
                            "limit": {"type": "integer", "minimum": 1, "maximum": 200, "default": 50},
                            "offset": {"type": "integer", "minimum": 0, "default": 0}
                        },
                        "additionalProperties": false
                    }
                },
                {
                    "name": "wiki_read_cached",
                    "description": "Read the cached content and metadata of an offline article by title.",
                    "annotations": {"readOnlyHint": true, "openWorldHint": false},
                    "inputSchema": {
                        "type": "object",
                        "properties": {
                            "title": {"type": "string", "description": "Article title to read."},
                            "wikiId": {"type": "string", "description": "Optional wiki GUID."},
                            "maxChars": {"type": "integer", "minimum": 256, "maximum": 32768, "default": 8192},
                            "offset": {"type": "integer", "minimum": 0, "default": 0}
                        },
                        "required": ["title"],
                        "additionalProperties": false
                    }
                },
                {
                    "name": "wiki_open",
                    "description": "Launch WikiViewer and open an article or search query via the wikiviewer:// protocol.",
                    "annotations": {"destructiveHint": false, "openWorldHint": false},
                    "inputSchema": {
                        "type": "object",
                        "properties": {
                            "title": {"type": "string", "description": "Article title to open."},
                            "wikiId": {"type": "string", "description": "Optional wiki GUID or host."},
                            "search": {"type": "string", "description": "Search query to open if title is omitted."}
                        },
                        "additionalProperties": false
                    }
                },
                {
                    "name": "wiki_diagnostics",
                    "description": "Read WikiViewer's local diagnostic logs (unhandled-error.log, browser-diagnostic.log, appearance-materials.json, article-load-metrics.json).",
                    "annotations": {"readOnlyHint": true, "openWorldHint": false},
                    "inputSchema": {"type": "object", "properties": {}, "additionalProperties": false}
                }
            ]
        })");
    }

    JsonObject Result(JsonObject const& data, bool structured)
    {
        JsonObject text;
        text.SetNamedValue(L"type", JsonValue::CreateStringValue(L"text"));
        text.SetNamedValue(L"text", JsonValue::CreateStringValue(data.Stringify()));
        JsonArray content;
        content.Append(text);
        JsonObject result;
        result.SetNamedValue(L"content", content);
        if (structured) result.SetNamedValue(L"structuredContent", data);
        return result;
    }

    JsonObject ToolError(hstring const& message)
    {
        JsonObject error;
        error.SetNamedValue(L"message", JsonValue::CreateStringValue(message));
        auto result = Result(error, false);
        result.SetNamedValue(L"isError", JsonValue::CreateBooleanValue(true));
        return result;
    }

    void Send(IJsonValue const& id, std::wstring_view field, JsonObject const& value)
    {
        JsonObject response;
        response.SetNamedValue(L"jsonrpc", JsonValue::CreateStringValue(L"2.0"));
        response.SetNamedValue(L"id", id ? id : JsonValue::CreateNullValue().as<IJsonValue>());
        response.SetNamedValue(field, value);
        std::cout << to_string(response.Stringify()) << '\n' << std::flush;
    }

    void Error(IJsonValue const& id, int code, std::wstring_view message)
    {
        JsonObject error;
        error.SetNamedValue(L"code", JsonValue::CreateNumberValue(code));
        error.SetNamedValue(L"message", JsonValue::CreateStringValue(message));
        Send(id, L"error", error);
    }

    hstring OptionalString(JsonObject const& args, wchar_t const* key)
    {
        if (!args || !args.HasKey(key)) return L"";
        auto val = args.Lookup(key);
        return val && val.ValueType() == JsonValueType::String ? val.GetString() : L"";
    }

    uint32_t OptionalUInt(JsonObject const& args, wchar_t const* key, uint32_t fallback)
    {
        if (!args || !args.HasKey(key)) return fallback;
        auto val = args.Lookup(key);
        if (!val || val.ValueType() != JsonValueType::Number) return fallback;
        double d = val.GetNumber();
        return d < 0 ? fallback : static_cast<uint32_t>(d);
    }

    void Serve(wiki::Store const& store)
    {
        std::vector<char> line(maxRequest + 1);
        std::wstring_view version;
        while (true)
        {
            if (!std::cin.getline(line.data(), static_cast<std::streamsize>(line.size())))
            {
                if (std::cin.eof() || std::cin.bad()) break;
                std::cin.clear();
                std::cin.ignore((std::numeric_limits<std::streamsize>::max)(), '\n');
                Error(nullptr, -32600, L"Request exceeds the 1 MiB limit.");
                continue;
            }
            if (line[0] == '\0') continue;

            JsonObject request;
            IJsonValue id;
            try
            {
                request = JsonObject::Parse(to_hstring(line.data()));
                if (request.HasKey(L"id")) id = request.Lookup(L"id");
                const hstring method = request.GetNamedString(L"method");

                if (method == L"initialize")
                {
                    JsonObject params = request.HasKey(L"params") ? request.GetNamedObject(L"params") : JsonObject();
                    hstring requested = params.HasKey(L"protocolVersion") ? params.GetNamedString(L"protocolVersion") : hstring(latestVersion);
                    version = requested == L"2025-06-18" ? L"2025-06-18" : latestVersion;

                    JsonObject toolsCap;
                    toolsCap.SetNamedValue(L"listChanged", JsonValue::CreateBooleanValue(false));
                    JsonObject caps;
                    caps.SetNamedValue(L"tools", toolsCap);
                    JsonObject serverInfo;
                    serverInfo.SetNamedValue(L"name", JsonValue::CreateStringValue(L"wiki-viewer"));
                    serverInfo.SetNamedValue(L"version", JsonValue::CreateStringValue(L"1.0.0"));

                    JsonObject result;
                    result.SetNamedValue(L"protocolVersion", JsonValue::CreateStringValue(version));
                    result.SetNamedValue(L"capabilities", caps);
                    result.SetNamedValue(L"serverInfo", serverInfo);
                    Send(id, L"result", result);
                }
                else if (method == L"notifications/initialized" || method == L"notifications/cancelled")
                {
                    continue;
                }
                else if (method == L"ping")
                {
                    Send(id, L"result", JsonObject());
                }
                else if (method == L"tools/list")
                {
                    Send(id, L"result", Tools());
                }
                else if (method == L"tools/call")
                {
                    JsonObject params = request.GetNamedObject(L"params");
                    hstring name = params.GetNamedString(L"name");
                    JsonObject args = params.HasKey(L"arguments") ? params.GetNamedObject(L"arguments") : JsonObject();
                    bool structured = version == L"2025-06-18" || version == latestVersion;

                    try
                    {
                        if (name == L"wiki_status")
                            Send(id, L"result", Result(store.Status(), structured));
                        else if (name == L"wiki_list_wikis")
                            Send(id, L"result", Result(store.ListWikis(), structured));
                        else if (name == L"wiki_list_favourites")
                            Send(id, L"result", Result(store.ListFavourites(OptionalString(args, L"wikiId")), structured));
                        else if (name == L"wiki_list_cached")
                            Send(id, L"result", Result(store.ListCached(OptionalString(args, L"wikiId"), OptionalUInt(args, L"limit", 50), OptionalUInt(args, L"offset", 0)), structured));
                        else if (name == L"wiki_read_cached")
                            Send(id, L"result", Result(store.ReadCached(OptionalString(args, L"title"), OptionalString(args, L"wikiId"), OptionalUInt(args, L"maxChars", 8192), OptionalUInt(args, L"offset", 0)), structured));
                        else if (name == L"wiki_open")
                            Send(id, L"result", Result(store.OpenInApp(OptionalString(args, L"title"), OptionalString(args, L"wikiId"), OptionalString(args, L"search")), structured));
                        else if (name == L"wiki_diagnostics")
                            Send(id, L"result", Result(store.Diagnostics(), structured));
                        else
                            Error(id, -32602, L"Unknown tool.");
                    }
                    catch (hresult_error const& ex)
                    {
                        Send(id, L"result", ToolError(ex.message()));
                    }
                    catch (std::exception const& ex)
                    {
                        Send(id, L"result", ToolError(to_hstring(ex.what())));
                    }
                }
                else
                {
                    if (id) Error(id, -32601, L"Method not found.");
                }
            }
            catch (std::exception const& ex)
            {
                if (id) Error(id, -32700, to_hstring(ex.what()));
            }
            catch (hresult_error const& ex)
            {
                if (id) Error(id, -32600, ex.message());
            }
        }
    }
}

int main()
{
    _setmode(_fileno(stdin), _O_BINARY);
    _setmode(_fileno(stdout), _O_BINARY);
    init_apartment(apartment_type::multi_threaded);
    wiki::Store store;
    Serve(store);
    return 0;
}
