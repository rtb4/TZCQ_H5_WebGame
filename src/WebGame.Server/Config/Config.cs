using System.Runtime.InteropServices;
using System.Text;

namespace WebGame.Server;

/// <summary>沿用旧服 INI 接口，始终从可执行文件目录读取配置。</summary>
public static class Config
{
    public static string iniPath = Path.Combine(AppContext.BaseDirectory, "config.ini");

    /// <summary>调用 Windows INI 读取接口，不记录配置正文。</summary>
    /// <param name="section">配置节。</param>
    /// <param name="key">配置键。</param>
    /// <param name="defaultValue">系统接口的默认文本。</param>
    /// <param name="result">接收文本的缓冲区。</param>
    /// <param name="size">缓冲区容量。</param>
    /// <param name="path">INI 的绝对路径。</param>
    /// <returns>实际读取的字符数。</returns>
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "GetPrivateProfileStringW")]
    private static extern uint GetPrivateProfileString(string section, string key, string defaultValue,
        StringBuilder result, uint size, string path);

    /// <summary>调用 Windows INI 写入接口。</summary>
    /// <param name="section">配置节。</param>
    /// <param name="key">配置键。</param>
    /// <param name="value">保存的值。</param>
    /// <param name="path">INI 的绝对路径。</param>
    /// <returns>系统写入是否成功。</returns>
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "WritePrivateProfileStringW",
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WritePrivateProfileString(string section, string key, string value, string path);

    /// <summary>读取 INI 文本；缺失值返回空字符串。</summary>
    /// <param name="node">配置节。</param>
    /// <param name="name">配置键。</param>
    /// <returns>读取到的文本。</returns>
    public static string GetIni(string node, string name) => GetIni(node, name, "");

    /// <summary>读取 INI 文本，并为缺失的配置使用给定默认值。</summary>
    /// <param name="node">配置节。</param>
    /// <param name="name">配置键。</param>
    /// <param name="defaults">缺失值的默认文本。</param>
    /// <returns>读取到的文本或默认值。</returns>
    public static string GetIni(string node, string name, string defaults)
    {
        // 保留空密码的语义，不自动采用旧服凭据。
        var text = new StringBuilder(8192);
        uint length = GetPrivateProfileString(node, name, "", text, (uint)text.Capacity, iniPath);
        // 截断配置会使路径或数据库配置产生歧义，应明确拒绝启动。
        if (length >= text.Capacity - 1)
            throw new InvalidDataException($"配置项 {node}/{name} 过长。");
        return length == 0 ? defaults : text.ToString();
    }

    /// <summary>保存指定 INI 项；失败时抛出异常，不记录敏感值。</summary>
    /// <param name="node">配置节。</param>
    /// <param name="name">配置键。</param>
    /// <param name="value">需要保存的值。</param>
    public static void WriteIni(string node, string name, string value)
    {
        // 将写入失败交给调用方，避免界面显示已保存而文件没有变更。
        if (!WritePrivateProfileString(node, name, value, iniPath))
            throw new IOException($"无法写入配置项 {node}/{name}。");
    }
}
