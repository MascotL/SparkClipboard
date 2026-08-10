using SparkClipboard.Core.History;

namespace SparkClipboard.Core.Ports;

public interface IClipboardHistoryQueryService
{
    Task<ClipListPage> ListHistoryAsync(ClipListRequest request, CancellationToken cancellationToken = default);
    Task<ClipListPage> ListFavoritesAsync(ClipListRequest request, CancellationToken cancellationToken = default);
    Task<ClipListItem> GetItemAsync(string id, CancellationToken cancellationToken = default);
    Task<ClipListItem> SetFavoriteAsync(string id, bool value, CancellationToken cancellationToken = default);
    Task<ClipListItem> SetPinnedAsync(string id, bool value, CancellationToken cancellationToken = default);
    Task<ClipDeleteResult> DeleteAsync(string id, CancellationToken cancellationToken = default);
}
