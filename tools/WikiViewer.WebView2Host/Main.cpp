#include <windows.h>
#include <shlobj.h>
#include <wrl.h>
#include <WebView2.h>

#include <winrt/Windows.ApplicationModel.h>
#include <winrt/Windows.ApplicationModel.AppService.h>
#include <winrt/Windows.Data.Json.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Storage.h>

#include <filesystem>
#include <functional>
#include <map>
#include <memory>
#include <mutex>
#include <queue>
#include <string>
#include <vector>

using namespace Microsoft::WRL;
using namespace winrt::Windows::ApplicationModel::AppService;
using namespace winrt::Windows::Foundation::Collections;
namespace fs = std::filesystem;

namespace
{
    constexpr UINT WM_RUN_WORK = WM_APP + 1;
    constexpr wchar_t kWindowClass[] = L"WikiViewerWebView2HostWindow";

    HWND g_mainHwnd = nullptr;
    std::mutex g_workMutex;
    std::queue<std::function<void()>> g_workQueue;

    void PostToUi(std::function<void()> fn)
    {
        {
            std::lock_guard<std::mutex> lock(g_workMutex);
            g_workQueue.push(std::move(fn));
        }
        if (g_mainHwnd) PostMessageW(g_mainHwnd, WM_RUN_WORK, 0, 0);
    }

    struct WebViewSession
    {
        HWND hwnd = nullptr;
        ComPtr<ICoreWebView2Controller> controller;
        ComPtr<ICoreWebView2> webview;
        EventRegistrationToken navToken{};
        std::function<void(bool)> onNavCompleted;
        std::function<void()> onVerifyClosed;
    };

    ComPtr<ICoreWebView2Environment> g_env;
    std::map<std::wstring, std::unique_ptr<WebViewSession>> g_sessions;

    std::wstring GetUserDataFolder()
    {
        try
        {
            auto cache = winrt::Windows::Storage::ApplicationData::Current().LocalCacheFolder().Path();
            return (fs::path(std::wstring_view(cache)) / L"WebView2Host").wstring();
        }
        catch (...)
        {
            wchar_t temp[MAX_PATH]{};
            GetTempPathW(MAX_PATH, temp);
            return (fs::path(temp) / L"WikiViewerWebView2Host").wstring();
        }
    }

    void EnsureEnvironment(std::function<void(HRESULT, ICoreWebView2Environment*)> done)
    {
        if (g_env)
        {
            done(S_OK, g_env.Get());
            return;
        }

        std::wstring userData = GetUserDataFolder();
        CreateCoreWebView2EnvironmentWithOptions(
            nullptr,
            userData.c_str(),
            nullptr,
            Callback<ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler>(
                [done](HRESULT hr, ICoreWebView2Environment* env) -> HRESULT
                {
                    if (SUCCEEDED(hr) && env) g_env = env;
                    done(hr, env);
                    return S_OK;
                }).Get());
    }

    LRESULT CALLBACK SessionWndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == WM_SIZE)
        {
            for (auto& kv : g_sessions)
            {
                if (kv.second && kv.second->hwnd == hwnd && kv.second->controller)
                {
                    RECT rc{};
                    GetClientRect(hwnd, &rc);
                    kv.second->controller->put_Bounds(rc);
                }
            }
        }
        else if (msg == WM_CLOSE)
        {
            ShowWindow(hwnd, SW_HIDE);
            for (auto& kv : g_sessions)
            {
                if (kv.second && kv.second->hwnd == hwnd && kv.second->onVerifyClosed)
                {
                    auto cb = std::move(kv.second->onVerifyClosed);
                    kv.second->onVerifyClosed = nullptr;
                    kv.second->onNavCompleted = nullptr;
                    cb();
                }
            }
            return 0;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    LRESULT CALLBACK MainWndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == WM_RUN_WORK)
        {
            std::queue<std::function<void()>> local;
            {
                std::lock_guard<std::mutex> lock(g_workMutex);
                std::swap(local, g_workQueue);
            }
            while (!local.empty())
            {
                local.front()();
                local.pop();
            }
            return 0;
        }
        else if (msg == WM_DESTROY)
        {
            PostQuitMessage(0);
            return 0;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    std::wstring GetString(ValueSet const& set, wchar_t const* key)
    {
        if (!set.HasKey(key)) return L"";
        auto val = set.Lookup(key);
        if (auto pv = val.try_as<winrt::Windows::Foundation::IPropertyValue>())
        {
            if (pv.Type() == winrt::Windows::Foundation::PropertyType::String)
                return std::wstring(pv.GetString());
        }
        return L"";
    }

    void SendReply(AppServiceRequest const& req, AppServiceDeferral const& deferral, ValueSet const& reply)
    {
        try
        {
            req.SendResponseAsync(reply).get();
        }
        catch (...) {}
        deferral.Complete();
    }

    void HandleRequest(AppServiceConnection const&, AppServiceRequestReceivedEventArgs const& args)
    {
        auto deferral = args.GetDeferral();
        auto req = args.Request();
        auto msg = req.Message();
        std::wstring cmd = GetString(msg, L"cmd");

        if (cmd == L"ping")
        {
            LPWSTR ver = nullptr;
            HRESULT hr = GetAvailableCoreWebView2BrowserVersionString(nullptr, &ver);
            ValueSet reply;
            if (SUCCEEDED(hr) && ver)
            {
                reply.Insert(L"ok", winrt::box_value(true));
                reply.Insert(L"version", winrt::box_value(winrt::hstring(ver)));
                CoTaskMemFree(ver);
            }
            else
            {
                reply.Insert(L"ok", winrt::box_value(false));
                reply.Insert(L"error", winrt::box_value(L"WebView2 runtime not available"));
            }
            SendReply(req, deferral, reply);
            return;
        }

        if (cmd == L"createSession")
        {
            std::wstring sid = GetString(msg, L"sessionId");
            PostToUi([req, deferral, sid]()
            {
                EnsureEnvironment([req, deferral, sid](HRESULT hr, ICoreWebView2Environment* env)
                {
                    if (FAILED(hr) || !env)
                    {
                        ValueSet reply;
                        reply.Insert(L"ok", winrt::box_value(false));
                        reply.Insert(L"error", winrt::box_value(L"Failed to create WebView2 environment"));
                        SendReply(req, deferral, reply);
                        return;
                    }

                    HWND hwnd = CreateWindowExW(
                        0, kWindowClass, L"WikiViewer Verification",
                        WS_OVERLAPPEDWINDOW, CW_USEDEFAULT, CW_USEDEFAULT, 960, 720,
                        nullptr, nullptr, GetModuleHandleW(nullptr), nullptr);

                    env->CreateCoreWebView2Controller(
                        hwnd,
                        Callback<ICoreWebView2CreateCoreWebView2ControllerCompletedHandler>(
                            [req, deferral, sid, hwnd](HRESULT hr2, ICoreWebView2Controller* controller) -> HRESULT
                            {
                                ValueSet reply;
                                if (FAILED(hr2) || !controller)
                                {
                                    DestroyWindow(hwnd);
                                    reply.Insert(L"ok", winrt::box_value(false));
                                    reply.Insert(L"error", winrt::box_value(L"Failed to create WebView2 controller"));
                                    SendReply(req, deferral, reply);
                                    return S_OK;
                                }

                                auto session = std::make_unique<WebViewSession>();
                                session->hwnd = hwnd;
                                session->controller = controller;
                                controller->get_CoreWebView2(&session->webview);

                                RECT rc{};
                                GetClientRect(hwnd, &rc);
                                controller->put_Bounds(rc);

                                auto* rawSession = session.get();
                                session->webview->add_NavigationCompleted(
                                    Callback<ICoreWebView2NavigationCompletedEventHandler>(
                                        [rawSession](ICoreWebView2*, ICoreWebView2NavigationCompletedEventArgs* navArgs) -> HRESULT
                                        {
                                            BOOL success = FALSE;
                                            if (navArgs) navArgs->get_IsSuccess(&success);
                                            if (rawSession->onNavCompleted)
                                            {
                                                auto cb = std::move(rawSession->onNavCompleted);
                                                rawSession->onNavCompleted = nullptr;
                                                cb(success != FALSE);
                                            }
                                            return S_OK;
                                        }).Get(),
                                    &session->navToken);

                                g_sessions[sid] = std::move(session);
                                reply.Insert(L"ok", winrt::box_value(true));
                                SendReply(req, deferral, reply);
                                return S_OK;
                            }).Get());
                });
            });
            return;
        }

        if (cmd == L"navigate")
        {
            std::wstring sid = GetString(msg, L"sessionId");
            std::wstring url = GetString(msg, L"url");
            PostToUi([req, deferral, sid, url]()
            {
                auto it = g_sessions.find(sid);
                if (it == g_sessions.end() || !it->second->webview)
                {
                    ValueSet reply;
                    reply.Insert(L"ok", winrt::box_value(false));
                    reply.Insert(L"error", winrt::box_value(L"Session not found"));
                    SendReply(req, deferral, reply);
                    return;
                }

                auto* session = it->second.get();
                session->onNavCompleted = [req, deferral, session](bool success)
                {
                    session->webview->ExecuteScript(
                        L"document.documentElement ? document.documentElement.outerHTML : ''",
                        Callback<ICoreWebView2ExecuteScriptCompletedHandler>(
                            [req, deferral, success](HRESULT, LPCWSTR jsonResult) -> HRESULT
                            {
                                ValueSet reply;
                                reply.Insert(L"ok", winrt::box_value(success));
                                reply.Insert(L"htmlJson", winrt::box_value(winrt::hstring(jsonResult ? jsonResult : L"\"\"")));
                                SendReply(req, deferral, reply);
                                return S_OK;
                            }).Get());
                };
                session->webview->Navigate(url.c_str());
            });
            return;
        }

        if (cmd == L"verify")
        {
            std::wstring sid = GetString(msg, L"sessionId");
            std::wstring url = GetString(msg, L"url");
            PostToUi([req, deferral, sid, url]()
            {
                auto it = g_sessions.find(sid);
                if (it == g_sessions.end() || !it->second->webview || !it->second->hwnd)
                {
                    ValueSet reply;
                    reply.Insert(L"ok", winrt::box_value(false));
                    reply.Insert(L"error", winrt::box_value(L"Session not found"));
                    SendReply(req, deferral, reply);
                    return;
                }

                auto* session = it->second.get();
                auto completed = std::make_shared<bool>(false);
                SetWindowTextW(session->hwnd, L"WikiViewer - Security Verification");
                SetWindowPos(session->hwnd, HWND_TOP, 120, 120, 900, 700, SWP_SHOWWINDOW);
                SetForegroundWindow(session->hwnd);
                if (session->controller)
                {
                    RECT rc{};
                    GetClientRect(session->hwnd, &rc);
                    session->controller->put_Bounds(rc);
                    session->controller->put_IsVisible(TRUE);
                }

                session->onVerifyClosed = [req, deferral, completed]()
                {
                    if (*completed) return;
                    *completed = true;
                    ValueSet reply;
                    reply.Insert(L"ok", winrt::box_value(false));
                    SendReply(req, deferral, reply);
                };

                session->onNavCompleted = [req, deferral, session, completed](bool success)
                {
                    if (*completed || !success) return;
                    session->webview->ExecuteScript(
                        L"(function(){var t=document.title||'';var h=location.hostname||'';var cf=h==='challenges.cloudflare.com'||/Just a moment|Attention Required|Security Check/i.test(t)||!!document.querySelector('#challenge-form,#cf-please-wait,#turnstile-wrapper,.cf-browser-verification');return cf?'challenge':'ok';})()",
                        Callback<ICoreWebView2ExecuteScriptCompletedHandler>(
                            [req, deferral, session, completed](HRESULT, LPCWSTR jsonResult) -> HRESULT
                            {
                                if (*completed) return S_OK;
                                std::wstring res = jsonResult ? jsonResult : L"";
                                if (res.find(L"ok") != std::wstring::npos)
                                {
                                    *completed = true;
                                    session->onVerifyClosed = nullptr;
                                    session->onNavCompleted = nullptr;
                                    if (session->controller) session->controller->put_IsVisible(FALSE);
                                    ShowWindow(session->hwnd, SW_HIDE);
                                    ValueSet reply;
                                    reply.Insert(L"ok", winrt::box_value(true));
                                    SendReply(req, deferral, reply);
                                }
                                return S_OK;
                            }).Get());
                };
                session->webview->Navigate(url.c_str());
            });
            return;
        }

        if (cmd == L"eval")
        {
            std::wstring sid = GetString(msg, L"sessionId");
            std::wstring script = GetString(msg, L"script");
            PostToUi([req, deferral, sid, script]()
            {
                auto it = g_sessions.find(sid);
                if (it == g_sessions.end() || !it->second->webview)
                {
                    ValueSet reply;
                    reply.Insert(L"ok", winrt::box_value(false));
                    reply.Insert(L"error", winrt::box_value(L"Session not found"));
                    SendReply(req, deferral, reply);
                    return;
                }

                winrt::Windows::Data::Json::JsonObject params;
                params.Insert(L"expression", winrt::Windows::Data::Json::JsonValue::CreateStringValue(script));
                params.Insert(L"awaitPromise", winrt::Windows::Data::Json::JsonValue::CreateBooleanValue(true));
                params.Insert(L"returnByValue", winrt::Windows::Data::Json::JsonValue::CreateBooleanValue(true));

                it->second->webview->CallDevToolsProtocolMethod(
                    L"Runtime.evaluate",
                    params.Stringify().c_str(),
                    Callback<ICoreWebView2CallDevToolsProtocolMethodCompletedHandler>(
                        [req, deferral](HRESULT hr, LPCWSTR returnObjectAsJson) -> HRESULT
                        {
                            ValueSet reply;
                            winrt::hstring outJson = L"null";
                            bool ok = SUCCEEDED(hr);
                            if (ok && returnObjectAsJson)
                            {
                                winrt::Windows::Data::Json::JsonObject root;
                                if (winrt::Windows::Data::Json::JsonObject::TryParse(returnObjectAsJson, root))
                                {
                                    if (root.HasKey(L"exceptionDetails"))
                                    {
                                        ok = false;
                                    }
                                    else if (root.HasKey(L"result"))
                                    {
                                        auto resObj = root.GetNamedObject(L"result");
                                        if (resObj.HasKey(L"value"))
                                        {
                                            outJson = resObj.Lookup(L"value").Stringify();
                                        }
                                    }
                                }
                            }
                            reply.Insert(L"ok", winrt::box_value(ok));
                            reply.Insert(L"resultJson", winrt::box_value(outJson));
                            SendReply(req, deferral, reply);
                            return S_OK;
                        }).Get());
            });
            return;
        }

        if (cmd == L"showVerify")
        {
            std::wstring sid = GetString(msg, L"sessionId");
            std::wstring url = GetString(msg, L"url");
            PostToUi([req, deferral, sid, url]()
            {
                auto it = g_sessions.find(sid);
                if (it == g_sessions.end() || !it->second->webview)
                {
                    ValueSet reply;
                    reply.Insert(L"ok", winrt::box_value(false));
                    SendReply(req, deferral, reply);
                    return;
                }

                ShowWindow(it->second->hwnd, SW_SHOW);
                SetForegroundWindow(it->second->hwnd);
                if (!url.empty()) it->second->webview->Navigate(url.c_str());

                ValueSet reply;
                reply.Insert(L"ok", winrt::box_value(true));
                SendReply(req, deferral, reply);
            });
            return;
        }

        if (cmd == L"hideVerify")
        {
            std::wstring sid = GetString(msg, L"sessionId");
            PostToUi([req, deferral, sid]()
            {
                auto it = g_sessions.find(sid);
                if (it != g_sessions.end() && it->second->hwnd)
                {
                    ShowWindow(it->second->hwnd, SW_HIDE);
                }
                ValueSet reply;
                reply.Insert(L"ok", winrt::box_value(true));
                SendReply(req, deferral, reply);
            });
            return;
        }

        if (cmd == L"closeSession")
        {
            std::wstring sid = GetString(msg, L"sessionId");
            PostToUi([req, deferral, sid]()
            {
                auto it = g_sessions.find(sid);
                if (it != g_sessions.end())
                {
                    if (it->second->controller) it->second->controller->Close();
                    if (it->second->hwnd) DestroyWindow(it->second->hwnd);
                    g_sessions.erase(it);
                }
                ValueSet reply;
                reply.Insert(L"ok", winrt::box_value(true));
                SendReply(req, deferral, reply);
            });
            return;
        }

        ValueSet reply;
        reply.Insert(L"ok", winrt::box_value(false));
        reply.Insert(L"error", winrt::box_value(L"Unknown command"));
        SendReply(req, deferral, reply);
    }
}

int WINAPI wWinMain(HINSTANCE hInstance, HINSTANCE, PWSTR, int)
{
    winrt::init_apartment(winrt::apartment_type::single_threaded);

    WNDCLASSW wc{};
    wc.lpfnWndProc = SessionWndProc;
    wc.hInstance = hInstance;
    wc.lpszClassName = kWindowClass;
    RegisterClassW(&wc);

    WNDCLASSW mainWc{};
    mainWc.lpfnWndProc = MainWndProc;
    mainWc.hInstance = hInstance;
    mainWc.lpszClassName = L"WikiViewerWebView2HostMain";
    RegisterClassW(&mainWc);

    g_mainHwnd = CreateWindowExW(0, L"WikiViewerWebView2HostMain", L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, hInstance, nullptr);

    AppServiceConnection connection;
    try
    {
        connection.AppServiceName(L"com.megabytesme.wikiviewer.webview2");
        connection.PackageFamilyName(winrt::Windows::ApplicationModel::Package::Current().Id().FamilyName());
        connection.RequestReceived(&HandleRequest);
        connection.ServiceClosed([](AppServiceConnection const&, AppServiceClosedEventArgs const&)
        {
            PostToUi([]() { PostQuitMessage(0); });
        });
        auto status = connection.OpenAsync().get();
        if (status != AppServiceConnectionStatus::Success)
        {
            return 1;
        }
    }
    catch (...)
    {
        return 1;
    }

    MSG msg{};
    while (GetMessageW(&msg, nullptr, 0, 0) > 0)
    {
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }

    g_sessions.clear();
    g_env = nullptr;
    return 0;
}
