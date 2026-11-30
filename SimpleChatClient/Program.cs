namespace SimpleChatClient;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        // Login screen -> main chat screen. "Logout" returns to the login screen.
        while (true)
        {
            using var service = new ChatService();

            using (var auth = new AuthForm(service))
            {
                if (auth.ShowDialog() != DialogResult.OK) return;
            }

            using var main = new MainForm(service);
            main.ShowDialog();
            if (!main.LoggedOut) return; // window closed with X -> exit app
        }
    }
}
