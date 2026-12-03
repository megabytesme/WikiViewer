# Privacy Policy

## Introduction

WikiViewer is an unofficial, third-party Windows application by MegaBytesMe for browsing MediaWiki-powered wikis, with online and offline caching capabilities. This policy explains what information the app handles when you use it.

## Information Collection and Use

### No Data Collection

MegaBytesMe does not collect, store, or have access to any of your personal data, browsing history, or credentials. The app includes no advertising, analytics, or telemetry and does not communicate with any servers controlled by the developer unless you explicitly configure your own resolver/proxy endpoint.

### Information Stored Locally on Your Device

To provide its features, WikiViewer stores certain information directly and only on your local device. This data is never transmitted to MegaBytesMe:

- **Cached Articles, Styles, and Media:** To enable offline access and improve performance, the app saves local copies of articles, stylesheets, and images/media you view or download.
- **Favourites and Watchlist:** Your list of favourited articles is saved locally on your device. When signed into a wiki account, the app can also sync with your wiki's watchlist.
- **Saved Credentials:** If you use the "Remember me" feature when signing into a wiki, or if you configure an optional Resolver/Proxy connection, your credentials are saved securely in **Windows Credential Manager / Credential Locker** on your device. They are only used to authenticate with the wiki or resolver you configured.
- **App Settings and Diagnostics:** Your preferences (such as selected wikis, appearance, reader mode, and download concurrency) and bounded local article-load timing metrics (`article-load-metrics.json`, which contain no article titles or credentials) are stored locally on your device.

## Third-Party Services

When you use WikiViewer, the app communicates directly with the servers of the MediaWiki sites you configure and browse (and, if enabled, any optional Resolver/Proxy server you configure). When this happens, the following information is sent to those servers, much as it would be in a standard web browser:

- **Standard Request Data:** Your IP address and a User-Agent string.
- **Browsing and Searching:** The titles of articles and search queries you request.
- **Login Credentials:** When you sign in to a wiki or configure a resolver, your username and password are sent directly to that server for authentication. MegaBytesMe does not intercept or view this information.

WikiViewer operates independently of the wikis you connect to, and your use of those sites is governed by their respective terms and privacy policies.

## Changes to This Privacy Policy

We may update this Privacy Policy from time to time. Any changes will be posted on this page.

## Contact

If you have any questions or suggestions about this Privacy Policy, please open an issue on GitHub: [https://github.com/megabytesme/WikiViewer/issues/new](https://github.com/megabytesme/WikiViewer/issues/new)

---

**Effective Date:** 03/12/2026
