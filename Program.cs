using System;
using System.Threading;
using System.Windows.Forms;

namespace StudyBlocker;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Проверяем, не запущена ли уже копия программы
        using Mutex mutex = new Mutex(true, "Global\\StudyBlocker_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            // Если копия уже работает — тихо закрываем дубликат
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new Form1());
    }
}
