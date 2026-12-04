#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <appmodel.h>
#include <fcntl.h>
#include <io.h>
#include <shellapi.h>

#include "WikiStore.h"
#include <winrt/Windows.ApplicationModel.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Storage.h>

#include <algorithm>
#include <cstdio>
#include <memory>
#include <stdexcept>
#include <string>
#include <string_view>

using namespace winrt;
using namespace Windows::Data::Json;
namespace fs = std::filesystem;

namespace
{
    constexpr size_t maxFileBytes = 4 * 1024 * 1024;
    using File = std::unique_ptr<std::FILE, decltype(&std::fclose)>;

    File OpenShared(fs::path const& path)
    {
        const HANDLE handle = CreateFileW(
            path.c_str(),
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            nullptr,
            OPEN_EXISTING,
            FILE_FLAG_SEQUENTIAL_SCAN,
            nullptr);
        if (handle == INVALID_HANDLE_VALUE)
        {
            const DWORD error = GetLastError();
            if (error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND)
                return File(nullptr, &std::fclose);
            throw_hresult(HRESULT_FROM_WIN32(error));
        }

        const int descriptor = _open_osfhandle(reinterpret_cast<intptr_t>(handle), _O_RDONLY | _O_BINARY);
        if (descriptor < 0)
        {
            CloseHandle(handle);
            throw std::runtime_error("Could not open local state file.");
        }
        File file(_fdopen(descriptor, "rb"), &std::fclose);
        if (!file)
        {
            _close(descriptor);
            throw std::runtime_error("Could not open file stream.");
        }
        return file;
    }

    std::string ReadUtf8(fs::path const& path, bool* found = nullptr)
    {
        auto file = OpenShared(path);
        if (!file)
        {
            if (found) *found = false;
            return {};
        }
        if (found) *found = true;

        std::string out;
        char buffer[8192];
        while (true)
        {
            const size_t n = std::fread(buffer, 1, sizeof(buffer), file.get());
            if (n > 0)
            {
                if (out.size() + n > maxFileBytes)
                    throw std::runtime_error("File exceeds 4 MiB read limit.");
                out.append(buffer, n);
            }
            if (n < sizeof(buffer)) break;
        }
        if (std::ferror(file.get()))
            throw std::runtime_error("Failed reading local state file.");

        if (out.size() >= 3 &&
            static_cast<unsigned char>(out[0]) == 0xEF &&
            static_cast<unsigned char>(out[1]) == 0xBB &&
            static_cast<unsigned char>(out[2]) == 0xBF)
        {
            out.erase(0, 3);
        }
        return out;
    }

    bool TryParseJsonValue(fs::path const& path, JsonValue& value)
    {
        bool found = false;
        std::string text = ReadUtf8(path, &found);
        if (!found || text.empty()) return false;
        return JsonValue::TryParse(to_hstring(text), value);
    }

    fs::path ResolveLocalState()
    {
        try
        {
            UINT32 len = 0;
            if (GetCurrentPackageFamilyName(&len, nullptr) == ERROR_INSUFFICIENT_BUFFER)
            {
                auto local = Windows::Storage::ApplicationData::Current().LocalFolder();
                return fs::path(std::wstring_view(local.Path()));
            }
        }
        catch (...) {}

        wchar_t localAppData[MAX_PATH]{};
        if (GetEnvironmentVariableW(L"LOCALAPPDATA", localAppData, MAX_PATH) > 0)
        {
            fs::path packages = fs::path(localAppData) / L"Packages";
            std::error_code ec;
            if (fs::exists(packages, ec))
            {
                for (auto const& entry : fs::directory_iterator(packages, ec))
                {
                    if (!entry.is_directory(ec)) continue;
                    std::wstring name = entry.path().filename().wstring();
                    if (name.rfind(L"MegaBytesMe.WikiViewer_", 0) == 0)
                    {
                        fs::path candidate = entry.path() / L"LocalState";
                        if (fs::exists(candidate, ec)) return candidate;
                    }
                }
            }
        }
        return {};
    }

    std::wstring UrlEncode(std::wstring_view value)
    {
        std::string utf8 = to_string(value);
        std::wstring encoded;
        encoded.reserve(utf8.size() * 2);
        constexpr wchar_t hex[] = L"0123456789ABCDEF";
        for (unsigned char c : utf8)
        {
            if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ||
                c == '-' || c == '_' || c == '.' || c == '~')
            {
                encoded.push_back(static_cast<wchar_t>(c));
            }
            else
            {
                encoded.push_back(L'%');
                encoded.push_back(hex[(c >> 4) & 0xF]);
                encoded.push_back(hex[c & 0xF]);
            }
        }
        return encoded;
    }

    bool EqualsIgnoreCase(std::wstring_view a, std::wstring_view b)
    {
        if (a.size() != b.size()) return false;
        for (size_t i = 0; i < a.size(); ++i)
        {
            if (towlower(a[i]) != towlower(b[i])) return false;
        }
        return true;
    }
}

namespace wiki
{
    Store::Store() : state(ResolveLocalState()) {}

    JsonObject Store::Status() const
    {
        JsonObject status;
        status.SetNamedValue(L"stateAvailable", JsonValue::CreateBooleanValue(!state.empty()));
        status.SetNamedValue(L"localStatePath", JsonValue::CreateStringValue(state.wstring()));

        uint32_t wikiCount = 0;
        uint32_t favCount = 0;
        uint32_t cachedCount = 0;

        if (!state.empty())
        {
            JsonValue val{ nullptr };
            if (TryParseJsonValue(state / L"wikis.json", val) && val.ValueType() == JsonValueType::Array)
                wikiCount = val.GetArray().Size();
            if (TryParseJsonValue(state / L"favourites.json", val) && val.ValueType() == JsonValueType::Array)
                favCount = val.GetArray().Size();

            std::error_code ec;
            fs::path cacheDir = state / L"ArticleCache";
            if (fs::exists(cacheDir, ec))
            {
                for (auto const& entry : fs::directory_iterator(cacheDir, ec))
                {
                    if (!entry.is_regular_file(ec)) continue;
                    std::wstring fname = entry.path().filename().wstring();
                    if (fname.size() > 5 && fname.substr(fname.size() - 5) == L".json" &&
                        (fname.size() <= 13 || fname.substr(fname.size() - 13) != L".article.json"))
                    {
                        ++cachedCount;
                    }
                }
            }
        }

        status.SetNamedValue(L"wikiCount", JsonValue::CreateNumberValue(wikiCount));
        status.SetNamedValue(L"favouriteCount", JsonValue::CreateNumberValue(favCount));
        status.SetNamedValue(L"cachedArticleCount", JsonValue::CreateNumberValue(cachedCount));
        return status;
    }

    JsonObject Store::ListWikis() const
    {
        JsonObject result;
        JsonArray wikis;
        if (!state.empty())
        {
            JsonValue val{ nullptr };
            if (TryParseJsonValue(state / L"wikis.json", val) && val.ValueType() == JsonValueType::Array)
                wikis = val.GetArray();
        }
        result.SetNamedValue(L"wikis", wikis);
        result.SetNamedValue(L"count", JsonValue::CreateNumberValue(wikis.Size()));
        return result;
    }

    JsonObject Store::ListFavourites(hstring const& wikiId) const
    {
        JsonObject result;
        JsonArray filtered;
        if (!state.empty())
        {
            JsonValue val{ nullptr };
            if (TryParseJsonValue(state / L"favourites.json", val) && val.ValueType() == JsonValueType::Array)
            {
                for (auto const& item : val.GetArray())
                {
                    if (item.ValueType() != JsonValueType::Object) continue;
                    auto obj = item.GetObject();
                    if (!wikiId.empty() && obj.HasKey(L"WikiId"))
                    {
                        if (!EqualsIgnoreCase(obj.GetNamedString(L"WikiId", L""), wikiId))
                            continue;
                    }
                    filtered.Append(obj);
                }
            }
        }
        result.SetNamedValue(L"favourites", filtered);
        result.SetNamedValue(L"count", JsonValue::CreateNumberValue(filtered.Size()));
        return result;
    }

    JsonObject Store::ListCached(hstring const& wikiId, uint32_t limit, uint32_t offset) const
    {
        JsonObject result;
        JsonArray items;
        uint32_t total = 0;

        if (!state.empty())
        {
            std::error_code ec;
            fs::path cacheDir = state / L"ArticleCache";
            if (fs::exists(cacheDir, ec))
            {
                for (auto const& entry : fs::directory_iterator(cacheDir, ec))
                {
                    if (!entry.is_regular_file(ec)) continue;
                    std::wstring fname = entry.path().filename().wstring();
                    if (fname.size() <= 5 || fname.substr(fname.size() - 5) != L".json") continue;
                    if (fname.size() > 13 && fname.substr(fname.size() - 13) == L".article.json") continue;

                    JsonValue val{ nullptr };
                    if (!TryParseJsonValue(entry.path(), val) || val.ValueType() != JsonValueType::Object)
                        continue;

                    auto obj = val.GetObject();
                    if (!wikiId.empty() && !EqualsIgnoreCase(obj.GetNamedString(L"WikiId", L""), wikiId))
                        continue;

                    if (total >= offset && items.Size() < limit)
                    {
                        JsonObject summary;
                        summary.SetNamedValue(L"title", JsonValue::CreateStringValue(obj.GetNamedString(L"Title", L"")));
                        summary.SetNamedValue(L"wikiId", JsonValue::CreateStringValue(obj.GetNamedString(L"WikiId", L"")));
                        summary.SetNamedValue(L"lastUpdatedUtc", JsonValue::CreateStringValue(obj.GetNamedString(L"LastUpdatedUtc", L"")));
                        items.Append(summary);
                    }
                    ++total;
                }
            }
        }

        result.SetNamedValue(L"articles", items);
        result.SetNamedValue(L"total", JsonValue::CreateNumberValue(total));
        result.SetNamedValue(L"offset", JsonValue::CreateNumberValue(offset));
        return result;
    }

    JsonObject Store::ReadCached(hstring const& title, hstring const& wikiId, uint32_t maxChars, uint32_t offset) const
    {
        if (title.empty()) throw std::runtime_error("Article title is required.");
        if (state.empty()) throw std::runtime_error("WikiViewer LocalState directory was not found.");

        std::error_code ec;
        fs::path cacheDir = state / L"ArticleCache";
        if (!fs::exists(cacheDir, ec)) throw std::runtime_error("ArticleCache directory does not exist.");

        for (auto const& entry : fs::directory_iterator(cacheDir, ec))
        {
            if (!entry.is_regular_file(ec)) continue;
            std::wstring fname = entry.path().filename().wstring();
            if (fname.size() <= 5 || fname.substr(fname.size() - 5) != L".json") continue;
            if (fname.size() > 13 && fname.substr(fname.size() - 13) == L".article.json") continue;

            JsonValue val{ nullptr };
            if (!TryParseJsonValue(entry.path(), val) || val.ValueType() != JsonValueType::Object)
                continue;

            auto meta = val.GetObject();
            if (!EqualsIgnoreCase(meta.GetNamedString(L"Title", L""), title))
                continue;
            if (!wikiId.empty() && !EqualsIgnoreCase(meta.GetNamedString(L"WikiId", L""), wikiId))
                continue;

            std::wstring stem = fname.substr(0, fname.size() - 5);
            fs::path articlePath = cacheDir / (stem + L".article.json");
            std::wstring contentText;
            std::wstring format = L"none";

            JsonValue articleVal{ nullptr };
            if (TryParseJsonValue(articlePath, articleVal) && articleVal.ValueType() == JsonValueType::Object)
            {
                auto art = articleVal.GetObject();
                if (art.HasKey(L"RawWikitext"))
                {
                    contentText = art.GetNamedString(L"RawWikitext", L"");
                    format = L"wikitext";
                }
                else if (art.HasKey(L"ExpandedHtml"))
                {
                    contentText = art.GetNamedString(L"ExpandedHtml", L"");
                    format = L"html";
                }
            }

            if (contentText.empty())
            {
                fs::path htmlPath = cacheDir / (stem + L".html");
                bool foundHtml = false;
                std::string rawHtml = ReadUtf8(htmlPath, &foundHtml);
                if (foundHtml)
                {
                    contentText = std::wstring(to_hstring(rawHtml));
                    format = L"html";
                }
            }

            uint32_t totalLength = static_cast<uint32_t>(contentText.size());
            std::wstring slice;
            bool hasMore = false;
            if (offset < totalLength)
            {
                uint32_t count = (std::min)(maxChars, totalLength - offset);
                slice = contentText.substr(offset, count);
                hasMore = (offset + count) < totalLength;
            }

            JsonObject result;
            result.SetNamedValue(L"title", JsonValue::CreateStringValue(meta.GetNamedString(L"Title", L"")));
            result.SetNamedValue(L"wikiId", JsonValue::CreateStringValue(meta.GetNamedString(L"WikiId", L"")));
            result.SetNamedValue(L"format", JsonValue::CreateStringValue(format));
            result.SetNamedValue(L"totalChars", JsonValue::CreateNumberValue(totalLength));
            result.SetNamedValue(L"offset", JsonValue::CreateNumberValue(offset));
            result.SetNamedValue(L"hasMore", JsonValue::CreateBooleanValue(hasMore));
            result.SetNamedValue(L"content", JsonValue::CreateStringValue(slice));
            return result;
        }

        throw std::runtime_error("Cached article not found.");
    }

    JsonObject Store::OpenInApp(hstring const& title, hstring const& wikiId, hstring const& search) const
    {
        std::wstring uri = L"wikiviewer://";
        if (!title.empty())
        {
            uri += L"open?title=" + UrlEncode(title);
            if (!wikiId.empty()) uri += L"&wiki=" + UrlEncode(wikiId);
        }
        else if (!search.empty())
        {
            uri += L"search?query=" + UrlEncode(search);
            if (!wikiId.empty()) uri += L"&wiki=" + UrlEncode(wikiId);
        }
        else
        {
            uri += L"open";
        }

        HINSTANCE res = ShellExecuteW(nullptr, L"open", uri.c_str(), nullptr, nullptr, SW_SHOWNORMAL);
        bool launched = reinterpret_cast<INT_PTR>(res) > 32;

        JsonObject out;
        out.SetNamedValue(L"launched", JsonValue::CreateBooleanValue(launched));
        out.SetNamedValue(L"uri", JsonValue::CreateStringValue(uri));
        return out;
    }

    JsonObject Store::Diagnostics() const
    {
        JsonObject out;
        out.SetNamedValue(L"stateAvailable", JsonValue::CreateBooleanValue(!state.empty()));
        if (state.empty()) return out;

        constexpr wchar_t const* files[] = {
            L"unhandled-error.log",
            L"browser-diagnostic.log",
            L"appearance-diagnostic.log",
            L"appearance-materials.json",
            L"article-load-metrics.json"
        };
        for (wchar_t const* name : files)
        {
            bool found = false;
            std::string content = ReadUtf8(state / name, &found);
            if (found)
            {
                if (content.size() > 8192) content = content.substr(content.size() - 8192);
                out.SetNamedValue(name, JsonValue::CreateStringValue(to_hstring(content)));
            }
        }
        return out;
    }
}
