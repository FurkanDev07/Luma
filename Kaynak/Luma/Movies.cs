using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace Luma;

internal sealed partial class MainWindow
{
    private readonly VideoEngine videos=new();
    private readonly DispatcherTimer videoTimer=new();
    private VideoClip? clip;
    private Task retiring=Task.CompletedTask;
    private bool videoPaused,videoEnded,configured;
    private long videoLength,videoPosition,clockTime,clockAt,nextPoll,startAt,lastScrub,pendingSeek,lastScrubTarget=-1;

    private async Task LoadVideoAsync(Photo file,CancellationToken token)
    {
        try
        {
            await retiring;
            token.ThrowIfCancellationRequested();
            var ready=await videos.OpenAsync(file,token);
            if(token.IsCancellationRequested || closed){ready.Dispose();return;}
            clip=ready;
            videoLength=ready.Info.Duration;
            StartPlayback(0);
        }
        catch(OperationCanceledException) { }
        catch(Exception ex)
        {
            if(token.IsCancellationRequested || closed)return;
            VideoFailure(ex switch
            {
                InvalidDataException => ex.Message,
                IOException or UnauthorizedAccessException => "Videoya erişilemiyor. Dosyanın konumunu ve izinlerini kontrol edin.",
                DllNotFoundException or BadImageFormatException => "Video bileşenleri eksik. Luma’yı ZIP dosyasından yeniden ayıklayın.",
                _ => "Video başlatılamadı. Dosya eksik, bozuk ya da desteklenmeyen bir biçimde olabilir."
            });
        }
    }
    private void StartPlayback(long from)
    {
        if(clip==null)return;
        var player=clip.Player;
        if(videoEnded)player.Stop();
        configured=videoEnded=false;
        clockTime=-1;nextPoll=0;clockAt=startAt=Environment.TickCount64;
        videoPosition=from;pendingSeek=from;
        ApplySound();
        if(!player.Play()){VideoFailure("Video oynatılamadı.");return;}
        if(speed!=1)player.SetRate(speed);
        ShowTimes();VideoButtonState();
        videoTimer.Start();
    }
    private void VideoTick()
    {
        if(clip==null || closed)return;
        try
        {
            var frames=clip.Frames;
            if(frames.Fresh && (loading || WindowState!=WindowState.Minimized || videoPaused))
            {
                if(canvas.Item==null)
                {
                    var bitmap=frames.CreateBitmap();
                    try {frames.CopyTo(bitmap);}
                    catch {bitmap.Dispose();throw;}
                    canvas.Set(new Picture(bitmap,false,new()),true);
                    loading=false;busy.IsVisible=false;loaderTimer.Stop();
                    if(videoPaused)clip.Player.SetPause(true);
                    VideoButtonState();
                    if(infoOpen)PopulateInfo();
                }
                else
                {
                    frames.CopyTo((WriteableBitmap)canvas.Item.Pixels);
                    canvas.InvalidateVisual();
                }
            }
            long now=Environment.TickCount64;
            if(now<nextPoll)return;
            nextPoll=now+55;
            var p=clip.Player;
            var state=p.State;
            if(state==VLCState.Error || (loading && (state==VLCState.Ended || now-startAt>11000)) ||
               (state==VLCState.Stopped && now-startAt>1500))
            {
                VideoFailure("Görüntü çözülemedi. Dosya hasarlı olabilir veya kullanılan video biçimi desteklenmiyor.");return;
            }
            if(state==VLCState.Ended)
            {
                videoTimer.Stop();videoEnded=true;videoPaused=false;
                if(videoLength>0)videoPosition=videoLength;
                ShowTimes();VideoButtonState();
                if(slideshow)Step(1);
                else if(repeatVideo && !seekBar.Dragging)StartPlayback(0);
                return;
            }
            if(state is not (VLCState.Playing or VLCState.Paused))return;
            if(!configured && !loading)
            {
                ApplySound();configured=true;
                if(speed!=1)p.SetRate(speed);
            }
            if(p.Length>0 && videoLength!=p.Length)
            {
                bool first=videoLength==0;videoLength=p.Length;
                if(first && infoOpen)PopulateInfo();
            }
            bool canSeek=!loading && videoLength>0 && p.IsSeekable;
            if(canSeek!=seekBar.IsEnabled)SetSeekable(canSeek);
            if(pendingSeek>0 && canSeek)
            {
                long dest=pendingSeek;pendingSeek=0;SeekVideo(dest);return;
            }
            // LibVLC'nin seyrek saat verilerini iki örnek arasında yumuşat.
            long time=Math.Max(0,p.Time);
            if(time!=clockTime) {clockTime=time;clockAt=now;}
            long offset=videoPaused || state==VLCState.Paused ? 0 : (long)(Math.Min(now-clockAt,450)*speed);
            videoPosition=Math.Clamp(time+offset,0,videoLength>0 ? videoLength:long.MaxValue);
            ShowTimes();
        }
        catch(Exception) {VideoFailure("Bu video oynatılırken bir hata oluştu. Başka bir dosya seçebilirsiniz.");}
    }
    private void ToggleVideo()
    {
        if(!OnVideo)return;
        singleClick.Stop();
        if(loading){videoPaused=!videoPaused;return;}
        if(clip==null){ShowAt(index);return;}
        if(videoEnded){StartPlayback(0);VideoKeyFocus();return;}
        videoPaused=!videoPaused;clip.Player.SetPause(videoPaused);
        clockTime=-1;nextPoll=0;VideoButtonState();VideoKeyFocus();
    }
    private void SkipVideo(int delta)
    {
        if(clip==null)return;
        SeekVideo(videoPosition+delta*1000L);VideoKeyFocus();
    }
    private void SeekVideo(long ms)
    {
        if(clip==null || loading || videoLength<=0)return;
        ms=Math.Clamp(ms,0,videoLength-1);
        if(videoEnded) {StartPlayback(ms);return;}
        var player=clip.Player;
        if(!player.IsSeekable){Notify("Bu video ileri veya geri sarılamıyor.");return;}
        player.Time=ms;
        clockAt=Environment.TickCount64;clockTime=videoPosition=ms;nextPoll=clockAt+110;
        ShowTimes();
    }
    private void StopVideo()
    {
        singleClick.Stop();videoTimer.Stop();
        seekBar.CancelDrag();volumeBar.CancelDrag();
        if(clip is { } old)
        {
            clip=null;
            if(closed)old.Dispose();
            else
            {
                if(old.Player.IsPlaying)old.Player.SetPause(true);
                // Stop, çözücü iş parçacıklarını bekler; dosya geçişinde arayüzü kilitleme.
                retiring=Task.Run(old.Dispose);
            }
        }
        videoLength=videoPosition=pendingSeek=lastScrub=0;lastScrubTarget=-1;
        videoPaused=videoEnded=configured=false;
        replay.IsVisible=false;
        if(!closed && OnVideo){ShowTimes();VideoButtonState();}
    }
    private void VideoFailure(string why)
    {
        StopVideo();
        loading=false;busy.IsVisible=false;loaderTimer.Stop();
        var old=canvas.Item;canvas.Set(null,true);old?.Dispose();
        errorText.Text=why;alert.IsVisible=true;
        if(infoOpen)PopulateInfo();
        ScheduleSlide();
    }
}
