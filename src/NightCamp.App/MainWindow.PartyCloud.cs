using System.Windows;
using System.Windows.Controls;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>ตั้งค่า › แมป › เชื่อมปาร์ตี้: ห้องข้ามเครื่องของหัวตี้กับลูกตี้</summary>
public partial class MainWindow
{
    PartyCloud? _cloud;
    string _partyKey = "";

    void LoadPartyCloud(AppSettings s)
    {
        CbPartyCloud.IsChecked = s.PartyCloudOn;
        TbPartyServer.Text = s.PartyCloudServer;
        TbPartyInvite.Text = s.PartyCloudInvite;
        _partyKey = s.PartyCloudKey;
        ShowPartyCloud();
    }

    void SavePartyCloud(AppSettings s)
    {
        s.PartyCloudOn = CbPartyCloud.IsChecked == true;
        s.PartyCloudServer = (TbPartyServer.Text ?? "").Trim();
        s.PartyCloudInvite = (TbPartyInvite.Text ?? "").Trim();
        s.PartyCloudKey = _partyKey;
    }

    string? PartyInvite() => RbPartyLeader.IsChecked == true ? PartyCloud.InviteOf(TbPartyServer.Text, _partyKey) : TbPartyInvite.Text;

    void PartyCloud_Changed(object sender, RoutedEventArgs e) => ShowPartyCloud();
    void PartyServer_Changed(object sender, TextChangedEventArgs e) => ShowPartyCloud();

    void ShowPartyCloud()
    {
        if (PanPartyCloud == null || TbPartyShare == null || TxtPartyCloud == null) return;
        bool lead = RbPartyLeader.IsChecked == true, on = CbPartyCloud.IsChecked == true;
        PanPartyCloud.Visibility = RbPartyOff.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        PanPartyCloudLead.Visibility = on && lead ? Visibility.Visible : Visibility.Collapsed;
        PanPartyCloudFollow.Visibility = on && !lead ? Visibility.Visible : Visibility.Collapsed;
        BtnPartyTest.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PanPartyLocalName.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        var share = PartyCloud.InviteOf(TbPartyServer.Text, _partyKey) ?? "";
        if (TbPartyShare.Text != share) TbPartyShare.Text = share;
        BtnPartyCopy.IsEnabled = share.Length > 0;
        BtnPartyRoom.IsEnabled = PartyCloud.ServerOf(TbPartyServer.Text) != null;
        BtnPartyRoom.Content = _partyKey.Length == 0 ? "สร้างห้อง" : "สร้างห้องใหม่";
        TxtPartyCloud.Text = on ? _cloud?.Status ?? "" : "";
    }

    void PartyRoom_Click(object sender, RoutedEventArgs e)
    {
        if (_partyKey.Length > 0 && AppDialog.Show(this, "สร้างห้องใหม่แล้วรหัสเดิมที่ให้เพื่อนไว้จะใช้ไม่ได้ ต้องส่งรหัสใหม่ให้เพื่อน", "สร้างห้องใหม่", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _partyKey = PartyCloud.NewLeaderKey();
        ShowPartyCloud();
        MarkDirty();
        TxtPartyCloud.Text = "สร้างแล้ว · กดบันทึกการตั้งค่า แล้วส่งรหัสห้องให้เพื่อน";
    }

    void PartyCopy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(TbPartyShare.Text); TxtPartyCloud.Text = "คัดลอกแล้ว · ส่งให้เพื่อนวางในช่องรหัสห้อง"; }
        catch (System.Runtime.InteropServices.ExternalException) { TxtPartyCloud.Text = "คัดลอกไม่ได้ ลองกดอีกครั้ง"; }
    }

    void PartyUsage_Click(object sender, RoutedEventArgs e)
    {
        new CloudUsageWindow(CloudAccount.PathNextTo(StatePath!)) { Owner = this }.Show();
    }

    async void PartyTest_Click(object sender, RoutedEventArgs e)
    {
        BtnPartyTest.IsEnabled = false;
        TxtPartyCloud.Text = "กำลังลองเชื่อม...";
        var (ok, text) = await PartyCloud.TestAsync(PartyInvite(), CancellationToken.None);
        TxtPartyCloud.Text = (ok ? "✓ " : "✕ ") + text;
        BtnPartyTest.IsEnabled = true;
    }
}
