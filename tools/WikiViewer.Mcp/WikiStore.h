#pragma once
#include <winrt/Windows.Data.Json.h>
#include <filesystem>

namespace wiki
{
    namespace json = winrt::Windows::Data::Json;

    class Store
    {
    public:
        Store();
        json::JsonObject Status() const;
        json::JsonObject ListWikis() const;
        json::JsonObject ListFavourites(winrt::hstring const& wikiId) const;
        json::JsonObject ListCached(winrt::hstring const& wikiId, uint32_t limit, uint32_t offset) const;
        json::JsonObject ReadCached(winrt::hstring const& title, winrt::hstring const& wikiId, uint32_t maxChars, uint32_t offset) const;
        json::JsonObject OpenInApp(winrt::hstring const& title, winrt::hstring const& wikiId, winrt::hstring const& search) const;
        json::JsonObject Diagnostics() const;

    private:
        std::filesystem::path state;
    };
}
