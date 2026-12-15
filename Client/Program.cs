namespace Lab06.Client;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        string profile = args.Length == 0 ? "daily" : args[0];
        if (profile.Length > 40 || profile.Length == 0 || !profile.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            MessageBox.Show("Tên hồ sơ chỉ gồm chữ Latin, số, gạch ngang hoặc gạch dưới (tối đa 40 ký tự).");
            return;
        }
        Application.Run(new MainForm(profile));
    }
}
