using System.ComponentModel;
using System.Text.Json;

using Avalonia.Threading;

namespace AvaloniaKit.Settings;

/// <summary>
/// 把一个设置对象存成 JSON 文件，下次启动时读回来。
/// <para>
/// 用法：<c>MySettings settings = JsonSettings.LoadAndTrack&lt;MySettings&gt;(path);</c>
/// 之后界面改了它的任何属性，过半秒自动存一次（连续拖动滑块时不会每一下都写硬盘）。
/// 设置类只要有无参构造函数、属性可读写、改了会发出属性变化通知（比如继承 ObservableObject）就行。
/// </para>
/// </summary>
public static class JsonSettings
{
    /// <summary>JSON 的格式：缩进，方便手动查看和修改。</summary>
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { WriteIndented = true };

    /// <summary>
    /// 读取设置文件。文件不存在或者内容坏了，就用默认值。
    /// </summary>
    /// <typeparam name="T">设置类。</typeparam>
    /// <param name="path">设置文件。</param>
    /// <returns>设置对象。</returns>
    public static T Load<T>(string path)
        where T : new()
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            // 文件坏了或者读不了：用默认值，下次保存时会覆盖掉坏的文件。
        }

        return new T();
    }

    /// <summary>
    /// 保存设置。写不了（比如目录没有权限）就算了，设置只是这一次不保存。
    /// </summary>
    /// <typeparam name="T">设置类。</typeparam>
    /// <param name="path">设置文件。</param>
    /// <param name="settings">设置对象。</param>
    public static void Save<T>(string path, T settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 读取设置，并且之后每次有属性变化就自动保存。
    /// </summary>
    /// <typeparam name="T">设置类。</typeparam>
    /// <param name="path">设置文件。</param>
    /// <returns>设置对象。</returns>
    public static T LoadAndTrack<T>(string path)
        where T : INotifyPropertyChanged, new()
    {
        T settings = Load<T>(path);

        // 每次变化都重新开始倒计时，停下来半秒以后才真正保存。
        DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (sender, e) =>
        {
            timer.Stop();
            Save(path, settings);
        };
        settings.PropertyChanged += (sender, e) =>
        {
            timer.Stop();
            timer.Start();
        };
        return settings;
    }
}