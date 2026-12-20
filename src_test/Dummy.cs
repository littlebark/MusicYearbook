using System;
using System.Windows.Forms;
using MusicBeePlugin;

namespace DummyPlugin
{
    // 最小对照组：只有 About，什么都不做。用来判断“新建 .NET 插件点设置是否必崩”。
    public class Plugin : MusicBeePlugin.Plugin
    {
        private PluginInfo about = new PluginInfo();

        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            MusicBeeApiInterface api = new MusicBeeApiInterface();
            api.Initialise(apiInterfacePtr);
            about.PluginInfoVersion = PluginInfoVersion;
            about.Name = "ZzDummy";
            about.Description = "dummy";
            about.Author = "";
            about.TargetApplication = "MusicBee";
            about.Type = PluginType.General;
            about.VersionMajor = 1;
            about.VersionMinor = 0;
            about.Revision = 1;
            about.MinInterfaceVersion = MinInterfaceVersion;
            about.MinApiRevision = MinApiRevision;
            about.ConfigurationPanelHeight = 0;
            return about;
        }

        public bool Configure(IntPtr panelHandle) { return false; }
        public void SaveSettings() { }
        public void Close(PluginCloseReason reason) { }
        public void Uninstall() { }
        public void ReceiveNotification(NotificationType source, object parameter) { }
    }
}
