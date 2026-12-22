using System;
using System.Collections.Generic;

namespace Browser {

    /// <summary>
    /// A saved favorite page shown in the Favorites sidebar tab.
    /// </summary>
    public sealed class FavoriteItem {

        public string Title { get; set; }

        public string Url { get; set; }

        public FavoriteItem() { }

        public FavoriteItem(string title, string url) {
            this.Title = title;
            this.Url   = url;
        }

    }

    internal static class FavoritesHelper {

        public static string GetUrlKey(string url) {
            string value = (url ?? string.Empty).Trim();
            return value.Length == 0 ? string.Empty : value.TrimEnd('/');
        }

        public static bool UrlEquals(string first, string second) {
            return string.Equals(GetUrlKey(first), GetUrlKey(second), StringComparison.OrdinalIgnoreCase);
        }

        public static string GetPageUrl(BrowserTab active) {
            if (active == null || active.IsClosed) return null;

            string url = active.Url?.Trim();
            if (string.IsNullOrEmpty(url) || string.Equals(url, "about:blank", StringComparison.OrdinalIgnoreCase)) {
                return null;
            }

            return url;
        }

        public static string GetPageTitle(BrowserTab active, string url) {
            string title = active?.Title?.Trim();
            if (string.IsNullOrWhiteSpace(title)
                || string.Equals(title, "New Tab", StringComparison.OrdinalIgnoreCase)
                || string.Equals(title, "about:blank", StringComparison.OrdinalIgnoreCase)) {
                title = url;
            }

            if (title.Length > 120) {
                title = title.Substring(0, 117) + "...";
            }

            return title;
        }

        public static bool ContainsUrl(IEnumerable<FavoriteItem> favorites, string url) {
            string key = GetUrlKey(url);
            if (key.Length == 0 || favorites == null) return false;

            foreach (FavoriteItem favorite in favorites) {
                if (favorite != null && string.Equals(GetUrlKey(favorite.Url), key, StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
            }

            return false;
        }

        public static bool AddCurrentPage(BrowserSettings settings, BrowserTab active) {
            if (settings == null) return false;

            string url = GetPageUrl(active);
            if (string.IsNullOrEmpty(url)) return false;

            List<FavoriteItem> favorites = settings.GetFavorites();
            if (ContainsUrl(favorites, url)) return false;

            favorites.Add(new FavoriteItem(GetPageTitle(active, url), url));
            settings.SetFavorites(favorites);
            return true;
        }

    }

}
