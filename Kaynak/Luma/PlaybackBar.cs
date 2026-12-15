using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static Luma.Ui;

namespace Luma;

internal sealed partial class MainWindow
{
    private readonly TextBlock playedText=Txt("00:00",13,Bright,FontWeight.Medium),
        endText=Txt("--:--",13,Muted,FontWeight.Medium), speedText=Txt("1×",13.5,null,FontWeight.SemiBold);
    private readonly MediaRail seekBar=new(false), volumeBar=new(true);
    private Border playbackBar=null!;
    private Button playVideo=null!, rewind=null!, fastForward=null!, muteButton=null!, speedButton=null!,
        repeatButton=null!,movieStrip=null!,replay=null!,movieFull=null!;
    private Control movieSeparator=null!, soundGroup=null!;
    private readonly DispatcherTimer singleClick=new();
    private int volume=75;
    private bool muted, repeatVideo;
    private float speed=1;
    private bool OnVideo => Target?.IsVideo==true;
    private bool HasSound => clip?.Info.HasSound==true;
    private bool VideoPlaying => OnVideo && clip!=null && !videoPaused && !videoEnded;
    private int OutputLevel => muted ? 0 : volume;
    private static string Clock(long ms,bool hours=false)
    {
        long sec=Math.Max(0,ms)/1000;
        return hours || sec>=3600 ? $"{sec/3600:00}:{sec/60%60:00}:{sec%60:00}" : $"{sec/60:00}:{sec%60:00}";
    }
    private static string SpeedLabel(float n)=>n.ToString("0.##",CultureInfo.GetCultureInfo("tr-TR"))+"×";

    private Border PlaybackBar()
    {
        var controls=Layout("Auto,Auto,*,Auto,Auto");
        rewind=IconButton("rewind","5 saniye geri  ·  J",()=>SkipVideo(-5),19,34);
        fastForward=IconButton("fast-forward","5 saniye ileri  ·  L",()=>SkipVideo(5),19,34);
        playVideo=Btn(new Symbol("play",18,true),"Oynat  ·  Boşluk",ToggleVideo,40,40,"main");
        playVideo.CornerRadius=new CornerRadius(20);
        controls.Place(Row(7,rewind,playVideo,fastForward));
        playedText.TextAlignment=endText.TextAlignment=TextAlignment.Center;
        playedText.Margin=new Thickness(12,0,5,0);endText.Margin=new Thickness(5,0,10,0);
        controls.Place(playedText,1);
        controls.Place(seekBar,2);
        seekBar.Describe=x=>Clock((long)(x*videoLength),videoLength>=3600000);
        seekBar.Edit=(x,commit)=>
        {
            long target=(long)Math.Round(x*videoLength);
            playedText.Text=Clock(target,videoLength>=3600000);
            long now=Environment.TickCount64;
            // Sürüklenirken ara kareler göster; bırakıldığında son konuma kesin olarak git.
            if(commit)
            {
                if(lastScrubTarget!=target || now-lastScrub>160)SeekVideo(target);
                lastScrub=0;lastScrubTarget=-1;
            }
            else if(!videoEnded && now-lastScrub>=160)
            {
                lastScrub=now;lastScrubTarget=target;SeekVideo(target);
            }
        };
        controls.Place(endText,3);
        muteButton=IconButton("volume-2","Sesi kapat  ·  M",ToggleMute,20,34);
        volumeBar.Width=92;
        volumeBar.Edit=(v,_)=>SetVolume((int)Math.Round(v*100),false);
        volumeBar.Describe=x=>$"Ses  %{x*100:0}";
        soundGroup=Row(0,muteButton,volumeBar);
        soundGroup.PointerWheelChanged+=(_,e)=>{VideoWheel(e.Delta.Y);e.Handled=true;};
        speedButton=Btn(Row(5,speedText,new Symbol("chevron-down",13)),"Oynatma hızı",SpeedMenu,66,34);
        repeatButton=IconButton("repeat","Videoyu yinele",ToggleRepeat,18,34);
        movieSeparator=Rule(20,7);
        movieStrip=IconButton("gallery-horizontal","Dosya şeridini göster / gizle  ·  T",ToggleStrip,19,35);
        movieFull=IconButton("maximize","Tam ekran  ·  F11",ToggleFull,18,34);
        var row=controls.Place(Row(5,Rule(20,7),soundGroup,speedButton,repeatButton,movieSeparator,movieStrip,movieFull),4);
        row.HorizontalAlignment=HorizontalAlignment.Right;
        singleClick.Interval=TimeSpan.FromMilliseconds(230);
        singleClick.Tick+=(_,_)=>{singleClick.Stop();if(OnVideo) ToggleVideo();};
        videoTimer.Interval=TimeSpan.FromMilliseconds(14);
        videoTimer.Tick+=(_,_)=>VideoTick();
        return new Border {Height=64,Child=controls,Background=Header,BorderBrush=Line,VerticalAlignment=VerticalAlignment.Bottom,IsVisible=false};
    }
    private void LayoutPlaybackBar()
    {
        if(playbackBar==null)return;
        bool tight=Bounds.Width<851;
        playbackBar.Padding=new Thickness(tight?10:20,0,tight?10:18,0);
        volumeBar.Width=tight ? 69 : 97;
        repeatButton.IsVisible=Bounds.Width>=745;
        movieStrip.IsVisible=!immersive;
        movieFull.IsVisible=immersive || Bounds.Width>=850;
        movieSeparator.IsVisible=movieStrip.IsVisible || movieFull.IsVisible;
        Grid.SetRow(playbackBar,immersive ? 1 : 2);
        playbackBar.Margin=immersive ? new Thickness(22,0,22,22) : default;
        playbackBar.CornerRadius=new CornerRadius(immersive?14:0);
        playbackBar.BorderThickness=immersive ? new Thickness(1) : new Thickness(0,1,0,0);
        playbackBar.Background=immersive ? Ink("#F0202020") : Header;
        playbackBar.BorderBrush=immersive ? Ink("#454640") : Line;
        movieFull.Content=new Symbol(immersive?"minimize":"maximize",18);
        Tip(movieFull,immersive ? "Tam ekrandan çık  ·  Esc":"Tam ekran  ·  F11");
        Highlight(movieStrip,strip.IsVisible);
        PlaybackVisibility();
    }
    private void PlaybackVisibility()
    {
        bar.IsVisible=!immersive && !OnVideo;
        playbackBar.IsVisible=OnVideo && (!immersive || fullTools.IsVisible);
        toast.Margin=new Thickness(0,0,0,immersive && playbackBar.IsVisible ? 102:20);
    }
    private void VideoButtonState()
    {
        bool available=clip!=null && !loading;
        videoTimer.Interval=TimeSpan.FromMilliseconds(videoPaused && available ? 75 : 14);
        playVideo.IsEnabled=available;
        playVideo.Content=new Symbol(videoEnded ? "refresh-cw" : VideoPlaying ? "pause":"play",18,!videoEnded,1.9);
        Tip(playVideo,(videoEnded?"Yeniden oynat":VideoPlaying?"Duraklat":"Oynat")+"  ·  Boşluk");
        replay.IsVisible=OnVideo && available && videoEnded;
        speedButton.IsEnabled=repeatButton.IsEnabled=available;
        speedText.Text=SpeedLabel(speed);
        Highlight(repeatButton,repeatVideo);
        Tip(repeatButton,repeatVideo?"Yinelemeyi kapat":"Videoyu yinele");
        SetSeekable(available && (videoEnded || clip!.Player.IsSeekable) && videoLength>0);
        UpdateVolumeUI();
    }
    private void SetSeekable(bool available)
    {
        rewind.IsEnabled=fastForward.IsEnabled=seekBar.IsEnabled=available;
        seekBar.Opacity=available?1:.5;
    }
    private void ShowTimes()
    {
        bool hours=videoLength>=3600000;
        playedText.Width=endText.Width=hours?66:46;
        endText.Text=videoLength>0?Clock(videoLength):"--:--";
        if(seekBar.Dragging)return;
        playedText.Text=Clock(videoPosition,hours);
        seekBar.Value=videoLength>0 ? (double)videoPosition/videoLength : 0;
    }
    private void UpdateVolumeUI()
    {
        bool sound=HasSound;
        muteButton.IsEnabled=volumeBar.IsEnabled=sound;
        volumeBar.Opacity=sound ? 1 : .4;
        int audible=sound ? OutputLevel : 0;
        volumeBar.Value=audible/100d;
        muteButton.Content=new Symbol(audible==0?"volume-x":audible<=40?"volume-1":"volume-2",20);
        Tip(muteButton,!sound ? "Bu videoda ses kanalı yok" : audible==0 ? "Sesi aç  ·  M" : $"Sesi kapat  ·  M  ·  %{volume}");
    }
    private void ApplySound()
    {
        if(clip is {Info.HasSound:true} current)current.Player.Volume=OutputLevel;
    }
    private void SetVolume(int amount,bool show)
    {
        if(!HasSound){if(show) Notify("Bu videoda ses kanalı yok.");return;}
        volume=Math.Clamp(amount,0,100);muted=false;
        ApplySound();UpdateVolumeUI();
        if(show) Notify(volume==0?"Ses kapalı":$"Ses  %{volume}");
    }
    private void VideoWheel(double delta)
    {
        if(OnVideo && delta!=0)SetVolume(OutputLevel+Math.Sign(delta)*5,true);
    }
    private void ToggleMute()
    {
        if(!HasSound){Notify("Bu videoda ses kanalı yok.");return;}
        if(volume==0){volume=60;muted=false;} else muted=!muted;
        ApplySound();UpdateVolumeUI();Notify(muted?"Ses kapalı":$"Ses  %{volume}");
    }
    private void ToggleRepeat()
    {
        if(!OnVideo || clip==null)return;
        repeatVideo=!repeatVideo;
        if(repeatVideo) StopSlideshow();
        VideoButtonState();Notify(repeatVideo ? "Video yinelenecek.":"Yineleme kapalı.");
    }
    private void SpeedMenu() => Popup(speedButton,PlacementMode.TopEdgeAlignedRight,
        new[]{.5f,.75f,1f,1.25f,1.5f,1.75f,2f}.Select(rate=>(Control)Menu(rate==1?"Normal  ·  1×":SpeedLabel(rate),
            speed==rate?"check":"gauge",()=>ChangeSpeed(rate))).ToArray());
    private void ChangeSpeed(float rate)
    {
        if(clip==null)return;
        if(!videoEnded && clip.Player.SetRate(rate)<0){Notify("Bu videonun oynatma hızı değiştirilemiyor.",true);return;}
        speed=rate;speedText.Text=SpeedLabel(speed);clockTime=-1;Notify("Oynatma hızı  "+speedText.Text);
    }
    private void OnCanvasClick(object? sender,PointerPressedEventArgs e)
    {
        if(e.GetCurrentPoint(canvas).Properties.IsRightButtonPressed)
        {
            singleClick.Stop();
            if(OnVideo)ShowVideoMenu();else ShowPhotoMenu();
        }
        else if(OnVideo && e.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed)
        {
            canvas.Focus();singleClick.Stop();
            if((e.ClickCount%2)==0)ToggleFull();else singleClick.Start();
            e.Handled=true;
        }
    }
    private void VideoKeyFocus()
    {
        if(immersive)FullControls(true);
    }
}
