namespace Luma;

internal sealed partial class MainWindow
{
    private readonly FavoriteStore favorites = new();
    private HashSet<string> stars = new(FavoriteStore.Comparer);
    private List<Photo>? returnAlbum;
    private int returnIndex;

    private bool RefreshFavorites()
    {
        try
        {
            var saved = favorites.Load();
            if (!saved.SetEquals(stars)) ApplyFavorites(saved);
            return true;
        }
        catch (Exception)
        {
            Notify("Favoriler.txt okunamadı. Dosya izinlerini ve UTF-8 kodlamasını kontrol edin.", true);
            return false;
        }
    }

    private void ToggleFavorite()
    {
        if (Target is not { } file) return;
        bool adding = !stars.Contains(file.FavoriteKey);
        HashSet<string> saved;
        try { saved = favorites.Set(file.FavoriteKey, adding); }
        catch (Exception)
        {
            Notify("Favoriler.txt güncellenemedi. Klasör izinlerini kontrol edip tekrar deneyin.", true);
            return;
        }
        ApplyFavorites(saved);
        Notify(adding ? "Favorilere eklendi." : "Favorilerden çıkarıldı.");
    }

    private void ApplyFavorites(HashSet<string> saved)
    {
        stars = saved;
        if (Target is not { } file) return;
        if (starOnly)
        {
            var kept = source.Where(photo => stars.Contains(photo.FavoriteKey)).ToList();
            if (kept.Count == 0) { LeaveFavorites(file); return; }
            visible = kept;
            int keep = visible.IndexOf(file);
            if (keep < 0) { ShowAt(Math.Min(index, visible.Count - 1)); return; }
            index = keep;
        }
        UpdateHeader();
        RefreshThumbs();
    }

    private void LeaveFavorites(Photo file)
    {
        if (returnAlbum is { } album) { Install(album, returnIndex); return; }
        starOnly = false;
        visible = source;
        index = Math.Max(0, visible.IndexOf(file));
        UpdateHeader();
        RefreshThumbs();
    }

    // Ctrl+H filtre olarak çalışmayı sürdürür. O albümde işaret yoksa
    // kullanıcıyı boş örnek koleksiyonunda bırakmak yerine kayıtlı listeyi aç.
    private void ToggleFilter()
    {
        if (Target is not { } file) return;
        StopSlideshow();
        if (starOnly) { LeaveFavorites(file); Notify("Albüm gösteriliyor."); return; }
        var matching = source.Where(f => stars.Contains(f.FavoriteKey)).ToList();
        if (matching.Count == 0) { _ = OpenFavoritesAsync(); return; }
        starOnly = true;
        visible = matching;
        int keep = visible.IndexOf(file);
        if (keep < 0) ShowAt(0);
        else { index = keep; UpdateHeader(); RefreshThumbs(); }
        Notify("Bu albümdeki favoriler gösteriliyor.");
    }

    // Tek bir favori bile olsa komşu dosyaları albüme ekleme. Geçici olarak
    // ulaşılamayan (örn. çıkartılan bir diskteki) kayıtlar metin dosyasında kalır.
    private async Task OpenFavoritesAsync()
    {
        if (closed || !RefreshFavorites()) return;
        if (stars.Count == 0) { Notify("Önce kalp düğmesiyle bir dosyayı favorilere ekleyin."); return; }
        StopSlideshow();
        var token = Begin(ref catalogJob);
        var saved = stars; // ApplyFavorites kümeyi değiştirir; mevcut örnek salt okunur.
        var sorting = order;
        try
        {
            var items = await Task.Run(() => Catalog.Favorites(saved, sorting, token), token);
            if (closed || token.IsCancellationRequested) return;
            items.RemoveAll(photo => !stars.Contains(photo.FavoriteKey));
            if (items.Count == 0)
            {
                Notify("Kayıtlı favorilere ulaşılamadı. Dosyaları ve bağlı sürücüleri kontrol edin.", true);
                return;
            }
            if (returnAlbum == null && source.Count > 0)
            {
                returnAlbum = source;
                returnIndex = Target is { } original ? Math.Max(0, source.IndexOf(original)) : 0;
            }
            int selected = items.FindIndex(p => Catalog.Paths.Equals(p.FavoriteKey, Target?.FavoriteKey));
            Install(items, Math.Max(0, selected), favoritesAlbum: true);
            int missing = stars.Count - items.Count;
            Notify(missing > 0 ? $"{items.Count} favori açıldı. {missing} kayıt bulunamadı, listede tutuldu."
                : "Tüm favoriler  ·  Albüme dönmek için Ctrl+H", missing > 0);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!closed && !token.IsCancellationRequested) Notify("Favoriler açılamadı. Dosya konumlarını kontrol edin.", true);
        }
    }
}
