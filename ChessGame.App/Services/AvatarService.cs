using System.IO;
using System.Windows.Media.Imaging;

namespace ChessGame.App.Services;

public static class AvatarService
{
    public const string DefaultAvatarPackUri =
        "pack://application:,,,/ChessGame.App;component/Assets/default-avatar.png";

    private static readonly Lazy<BitmapImage?> DefaultAvatarCache =
        new(LoadDefaultAvatarInternal, isThreadSafe: true);

    public static BitmapImage? DefaultAvatar => DefaultAvatarCache.Value;

    public static BitmapImage? FromBase64OrDefault(string? base64)
    {
        if (!string.IsNullOrWhiteSpace(base64))
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(base64);
                BitmapImage? decoded = DecodeBytes(bytes);
                if (decoded is not null)
                    return decoded;
            }
            catch
            {
                // Некорректный Base64 — используем дефолтный аватар
            }
        }

        return DefaultAvatar;
    }

    public static BitmapImage? FromFileOrDefault(string? filePath)
    {
        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                BitmapImage? decoded = DecodeBytes(bytes);
                if (decoded is not null)
                    return decoded;
            }
            catch
            {
                // Файл недоступен или повреждён — используем дефолтный аватар
            }
        }

        return DefaultAvatar;
    }

    private static BitmapImage? DecodeBytes(byte[] bytes)
    {
        if (bytes.Length == 0)
            return null;

        var image = new BitmapImage();
        using var ms = new MemoryStream(bytes);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = ms;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static BitmapImage? LoadDefaultAvatarInternal()
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(DefaultAvatarPackUri, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}