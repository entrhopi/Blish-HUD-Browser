using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Browser {

    /// <summary>
    /// Turns whatever the user typed in the address bar into a URL or a search query URL.
    /// </summary>
    public static class AddressParser {

        private static readonly Regex SchemeRegex = new Regex(@"^[a-zA-Z][a-zA-Z0-9+.\-]*:", RegexOptions.Compiled);
        private static readonly Regex HostWithPortRegex = new Regex(@"^(localhost|127\.0\.0\.1|\[::1\]|(?:[a-zA-Z0-9\-]+\.)+[a-zA-Z]{2,}):\d{1,5}(?:[/?#].*)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// Resolves user input to an absolute URL. Returns <c>null</c> if the input is empty.
        /// </summary>
        public static string Normalize(string input, string searchUrlTemplate) {
            if (string.IsNullOrWhiteSpace(input)) return null;

            string value = input.Trim();
            if (value.Length == 0) return null;

            // Explicit, allowed schemes are kept as typed.
            if (SchemeRegex.IsMatch(value)) {
                if (IsAllowedExplicitUrl(value, out string explicitUrl)) {
                    return explicitUrl;
                }

                // "localhost:3000" and "example.com:8080/path" look like scheme matches but are host:port.
                if (!HostWithPortRegex.IsMatch(value)) {
                    return BuildSearchUrl(value, searchUrlTemplate);
                }
            }

            // Host names with a scheme omitted.
            if (LooksLikeHost(value)) {
                bool preferHttp = value.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)
                                  || value.StartsWith("127.", StringComparison.Ordinal)
                                  || value.StartsWith("10.", StringComparison.Ordinal)
                                  || value.StartsWith("192.168.", StringComparison.Ordinal)
                                  || value.StartsWith("[::1]", StringComparison.Ordinal)
                                  || HostWithPortRegex.IsMatch(value) && !value.Contains(".");

                string candidate = (preferHttp ? "http://" : "https://") + value;
                if (IsAllowedExplicitUrl(candidate, out string normalizedHostUrl)) {
                    return normalizedHostUrl;
                }
            }

            return BuildSearchUrl(value, searchUrlTemplate);
        }

        private static bool LooksLikeHost(string value) {
            if (value.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0) return false;

            string hostPart = value;
            int slash = hostPart.IndexOfAny(new[] { '/', '?', '#' });
            if (slash >= 0) hostPart = hostPart.Substring(0, slash);

            if (hostPart.Length == 0) return false;

            if (hostPart.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)) return true;
            if (hostPart.StartsWith("127.", StringComparison.Ordinal)) return true;
            if (hostPart.StartsWith("10.", StringComparison.Ordinal)) return true;
            if (hostPart.StartsWith("192.168.", StringComparison.Ordinal)) return true;
            if (hostPart.StartsWith("[::1]", StringComparison.Ordinal)) return true;

            // Strip a trailing :port before checking for a dot in the host name.
            int colon = hostPart.LastIndexOf(':');
            if (colon > 0 && colon < hostPart.Length - 1 && IsAllDigits(hostPart, colon + 1)) {
                hostPart = hostPart.Substring(0, colon);
            }

            return hostPart.IndexOf('.') > 0 && hostPart.IndexOf('.') < hostPart.Length - 1;
        }

        private static bool IsAllDigits(string value, int startIndex) {
            for (int i = startIndex; i < value.Length; i++) {
                if (value[i] < '0' || value[i] > '9') return false;
            }

            return startIndex < value.Length;
        }

        private static bool IsAllowedExplicitUrl(string value, out string normalizedUrl) {
            normalizedUrl = null;

            if (!Uri.TryCreate(value, UriKind.Absolute, out Uri uri)) return false;

            switch (uri.Scheme.ToLowerInvariant()) {
                case "http":
                case "https":
                case "file":
                    normalizedUrl = value;
                    return true;
                case "about":
                    if (string.Equals(value, "about:blank", StringComparison.OrdinalIgnoreCase)) {
                        normalizedUrl = "about:blank";
                        return true;
                    }
                    return false;
                default:
                    return false;
            }
        }

        private static string BuildSearchUrl(string query, string searchUrlTemplate) {
            string template = string.IsNullOrWhiteSpace(searchUrlTemplate)
                ? BrowserSettings.DefaultSearchUrl
                : searchUrlTemplate.Trim();

            if (!template.Contains("{0}")) {
                template = BrowserSettings.DefaultSearchUrl;
            }

            string encoded = Uri.EscapeDataString(query);
            string result;

            try {
                result = string.Format(CultureInfo.InvariantCulture, template, encoded);
            } catch (FormatException) {
                result = string.Format(CultureInfo.InvariantCulture, BrowserSettings.DefaultSearchUrl, encoded);
            }

            return IsAllowedExplicitUrl(result, out string normalized) ? normalized : result;
        }

    }

}
