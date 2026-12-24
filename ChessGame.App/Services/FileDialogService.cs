using Microsoft.Win32;

namespace ChessGame.App.Services;

public interface IFileDialogService
{
    string? PickImageFile(string title);
}

public sealed class WpfFileDialogService : IFileDialogService
{
    public string? PickImageFile(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "Изображения (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|Все файлы (*.*)|*.*"
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
