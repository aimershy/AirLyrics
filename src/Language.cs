using System;
using System.Collections.Generic;

namespace AirLyrics
{
    // Keys are the default interface strings. Lyrics, artist names and file paths never go through this table.
    internal static class Language
    {
        public static readonly string[] Codes={"zh-CN","zh-TW","en-US","ja-JP"};
        public static readonly string[] Names={"简体中文","繁體中文","English","日本語"};
        static readonly Dictionary<string,string[]> Strings = new Dictionary<string,string[]> {
            ["轻词"]=new[]{"輕詞","AirLyrics","AirLyrics"},
            ["桌面歌词"]=new[]{"桌面歌詞","Desktop lyrics","デスクトップ歌詞"},
            ["在 Apple Music 播放一首歌"]=new[]{"在 Apple Music 播放一首歌","Play a song in Apple Music","Apple Music で曲を再生してください"},
            ["缩小字号"]=new[]{"縮小字級","Smaller text","文字を小さく"},
            ["放大字号"]=new[]{"放大字級","Larger text","文字を大きく"},
            ["歌词延后 0.25 秒"]=new[]{"歌詞延後 0.25 秒","Show lyrics 0.25 s later","歌詞を 0.25 秒遅らせる"},
            ["歌词提前 0.25 秒"]=new[]{"歌詞提前 0.25 秒","Show lyrics 0.25 s earlier","歌詞を 0.25 秒早める"},
            ["锁定并穿透，单击托盘图标解锁"]=new[]{"鎖定並穿透，按一下系統匣圖示解鎖","Lock and click through. Click the tray icon to unlock.","クリックを透過します。トレイのアイコンで解除できます"},
            ["歌词设置"]=new[]{"歌詞設定","Lyric settings","歌詞設定"},
            ["隐藏到系统托盘"]=new[]{"隱藏至系統匣","Hide to tray","トレイに隠す"},
            ["退出轻词"]=new[]{"結束輕詞","Quit AirLyrics","AirLyrics を終了"},
            ["隐藏桌面歌词"]=new[]{"隱藏桌面歌詞","Hide lyrics","歌詞を非表示"},
            ["显示桌面歌词"]=new[]{"顯示桌面歌詞","Show lyrics","歌詞を表示"},
            ["解锁并显示歌词"]=new[]{"解鎖並顯示歌詞","Unlock and show lyrics","ロックを解除して表示"},
            ["锁定并允许鼠标穿透"]=new[]{"鎖定並允許滑鼠穿透","Lock and click through","ロックしてクリックを透過"},
            ["回到屏幕底部"]=new[]{"移回螢幕底部","Move to bottom of screen","画面下部に戻す"},
            ["显示第二行"]=new[]{"顯示第二行","Show second line","2 行目を表示"},
            ["第二行优先显示中文翻译"]=new[]{"第二行優先顯示中文翻譯","Prefer Chinese translation on line 2","2 行目は中国語訳を優先"},
            ["逐字高亮"]=new[]{"逐字醒目顯示","Highlight words as sung","歌に合わせて文字を強調"},
            ["半透明底色"]=new[]{"半透明背景","Translucent background","半透明の背景"},
            ["歌词颜色"]=new[]{"歌詞顏色","Lyric color","歌詞の色"},
            ["字体"]=new[]{"字型","Font","フォント"},
            ["行间距"]=new[]{"行距","Line gap","行間"},
            ["默认字体"]=new[]{"預設字型","Default font","標準フォント"},
            ["搜索本机字体"]=new[]{"搜尋電腦上的字型","Search installed fonts","フォントを検索"},
            ["未找到匹配的字体"]=new[]{"找不到相符的字型","No fonts found","該当するフォントがありません"},
            ["缓存苹果原版歌词"]=new[]{"快取蘋果原版歌詞","Cache Apple Music lyrics","Apple Music の原版歌詞を保存"},
            ["扫描本机原版歌词"]=new[]{"掃描本機原版歌詞","Scan local lyrics","端末の歌詞を検索"},
            ["逐字 {0} · 逐行 {1}"]=new[]{"逐字 {0} · 逐行 {1}","Word sync {0} · Line sync {1}","単語同期 {0} · 行同期 {1}"},
            ["统计中…"]=new[]{"統計中…","Counting…","集計中…"},
            ["扫描中…"]=new[]{"掃描中…","Scanning…","検索中…"},
            ["缓存已关闭"]=new[]{"快取已關閉","Cache off","保存はオフ"},
            ["批量缓存"]=new[]{"批次快取","Cache queue","一括保存"},
            ["自动跳过"]=new[]{"自動跳過","Auto-skip","自動スキップ"},
            ["停止批量缓存"]=new[]{"停止批次快取","Stop caching","一括保存を停止"},
            ["本批 {0} 首"]=new[]{"本批 {0} 首","{0} cached","今回 {0} 曲"},
            ["开始自动切歌"]=new[]{"開始自動切歌","Start auto-advance","自動で曲を進める"},
            ["继续播放并缓存"]=new[]{"繼續播放並快取","Resume & cache","再生を再開して保存"},
            ["取消"]=new[]{"取消","Cancel","キャンセル"},
            ["请先开启「缓存苹果原版歌词」。"]=new[]{
                "請先開啟「快取蘋果原版歌詞」。","Turn on “Cache Apple Music lyrics” first.","「Apple Music の原版歌詞を保存」をオンにしてください。"},
            ["正在准备本机缓存，请稍候。"]=new[]{
                "正在準備本機快取，請稍候。","Preparing the local cache…","端末のキャッシュを準備しています。"},
            ["未检测到当前曲目，请先在 Apple Music 播放一首歌。"]=new[]{
                "未偵測到目前的曲目，請先在 Apple Music 播放一首歌。","No song detected. Play a song in Apple Music first.","曲が見つかりません。まず Apple Music で曲を再生してください。"},
            ["正在等待 Apple Music 提供歌曲时长。"]=new[]{
                "正在等待 Apple Music 提供歌曲長度。","Waiting for the song length from Apple Music…","Apple Music から曲の長さを取得しています。"},
            ["请在 Apple Music 中关闭随机播放和循环播放。"]=new[]{
                "請在 Apple Music 中關閉隨機播放和重複播放。","Turn off shuffle and repeat in Apple Music.","Apple Music でシャッフルとリピートをオフにしてください。"},
            ["请在 Apple Music 中点播放，再开始缓存。"]=new[]{
                "請在 Apple Music 中點播放，再開始快取。","Press Play in Apple Music before caching.","保存を始める前に Apple Music で再生ボタンを押してください。"},
            ["继续播放后会重新核对这首歌，不会直接跳过。"]=new[]{
                "繼續播放後會重新核對這首歌，不會直接跳過。","Playback resumes on this song. AirLyrics checks it again before moving on.","この曲から再生を再開します。曲を飛ばさずに歌詞を再確認します。"},
            ["正在处理，请稍候。"]=new[]{
                "正在處理，請稍候。","Please wait while AirLyrics finishes…","処理中です。しばらくお待ちください。"},
            ["轻词只处理 Apple Music 当前播放队列。每首歌都会实际播放。"]=new[]{
                "只會依序切換 Apple Music 目前佇列中的歌曲，歌曲會實際播放。",
                "Songs will actually play. AirLyrics only advances through your current Apple Music queue, in order.",
                "Apple Music の現在のキューにある曲だけを順に切り替えます。実際に曲が再生されます。"},
            ["手动打开 Apple Music 歌词面板。"]=new[]{
                "手動開啟 Apple Music 歌詞面板。","Open the lyrics panel in Apple Music.","Apple Music で歌詞パネルを手動で開きます。"},
            ["关闭随机播放、循环播放和自动播放。"]=new[]{
                "關閉隨機播放、重複播放和自動播放。","Turn off shuffle, repeat and autoplay.","シャッフル、リピート、自動再生をオフにします。"},
            ["选好要缓存的第一首歌。"]=new[]{
                "選好要快取的第一首歌。","Select the first song you want to cache.","保存したい最初の曲を選びます。"},
            ["只计入已核实并保存的 Apple Music 原版歌词。逐字歌词确认后即可切歌。若只有逐行歌词，等满 20 秒才计入本批并切歌。"]=new[]{
                "只計入已核實並儲存的 Apple Music 原版歌詞。確認逐字歌詞後即可切歌。若只有逐行歌詞，等滿 20 秒才計入本批並切歌。",
                "Only verified, saved Apple Music lyrics count. Word sync advances the queue immediately. With line sync alone, AirLyrics waits the full 20 seconds before counting the song and moving on.",
                "確認・保存済みの Apple Music の歌詞が対象です。単語同期ならすぐに次へ進みます。行同期だけなら 20 秒待ってから曲数に加え、次へ進みます。"},
            ["等满 20 秒仍未核实苹果原版歌词时，开启则将本曲记入「未缓存歌曲」并切歌，关闭则停止批量缓存并尝试暂停。"]=new[]{
                "等滿 20 秒仍未核實蘋果原版歌詞時，開啟則將本曲記入「未快取歌曲」並切歌，關閉則停止批次快取並嘗試暫停。",
                "If Apple Music lyrics are still unverified after 20 seconds, Auto-skip adds the track to “Uncached songs” and moves on. With it off, AirLyrics stops caching and tries to pause.",
                "20 秒後も Apple Music の歌詞を確認できない場合、オンなら「未保存の曲」に記録して次へ進みます。オフなら一括保存を止め、一時停止を試みます。"},
            ["等待期间若已临近曲末，轻词仍会停止并尝试暂停。其他平台补词和手动导入不算原版。"]=new[]{
                "等待期間若已接近曲末，輕詞仍會停止並嘗試暫停。其他平台補充的歌詞和手動匯入的歌詞不算原版。",
                "If the song nears its end while waiting, AirLyrics still stops and tries to pause. Other services and manual imports don’t count.",
                "待機中に曲の終わりが近づくと、設定にかかわらず一括保存を止め、一時停止を試みます。他社の歌詞や手動で読み込んだ歌詞は対象外です。"},
            ["只扫描 Apple Music 已写入本机的原版逐字歌词，不联网下载。\n原版逐行歌词在播放该曲时核实后单独保存。"]=new[]{
                "只掃描 Apple Music 已寫入本機的原版逐字歌詞，不連網下載。\n原版逐行歌詞在播放該曲時核實後另外儲存。",
                "Scans only local word-synced Apple Music lyrics. No downloads.\nLine-synced lyrics are verified and saved separately during playback.",
                "Apple Music の端末内の単語同期歌詞だけを検索します。ダウンロードは行いません。\n行同期歌詞は曲の再生時に確認し、別に保存します。"},
            ["已核实的 Apple Music 原版逐字和逐行歌词分别在本机加密保存。\n关闭后会清空两种缓存、未缓存歌曲清单和队列记录。"]=new[]{
                "已核實的 Apple Music 原版逐字和逐行歌詞分別在本機加密儲存。\n關閉後會清空兩種快取、未快取歌曲清單和佇列記錄。",
                "AirLyrics stores verified Apple Music lyrics in separate encrypted\ncaches on this PC for word and line sync. Turning this off clears both caches, the uncached songs list and the saved queue.",
                "確認済みの Apple Music の単語同期歌詞と行同期歌詞を別々に暗号化して端末に保存します。\nオフにすると両方のキャッシュ、未保存の曲の一覧、保存したキューの記録を消去します。"},
            ["自动校准"]=new[]{"自動校準","Auto-sync","自動同期"},
            ["切歌时自动对齐，播放中持续纠偏。手动校准仍生效。"]=new[]{
                "切換歌曲時自動對齊，播放中持續修正時間差。手動校準仍有效。",
                "Syncs each new song and corrects drift during playback.\nManual offsets still apply.",
                "曲が変わると自動で同期し、再生中のずれも補正します。\n手動調整も有効です。"},
            ["全局校准"]=new[]{"全域校準","All songs","すべての曲"},
            ["本曲微调"]=new[]{"本曲微調","This song","この曲のみ"},
            ["所有歌曲提前 0.25 秒"]=new[]{"所有歌曲提前 0.25 秒","All songs 0.25 s earlier","全曲を 0.25 秒早く"},
            ["所有歌曲延后 0.25 秒"]=new[]{"所有歌曲延後 0.25 秒","All songs 0.25 s later","全曲を 0.25 秒遅く"},
            ["仅本曲提前 0.05 秒"]=new[]{"僅本曲提前 0.05 秒","This song 0.05 s earlier","この曲だけ 0.05 秒早く"},
            ["仅本曲延后 0.05 秒"]=new[]{"僅本曲延後 0.05 秒","This song 0.05 s later","この曲だけ 0.05 秒遅く"},
            ["本曲总校准"]=new[]{"本曲總校準","Total offset","合計"},
            ["字间距"]=new[]{"字距","Spacing","字間"},
            ["优先显示中文翻译"]=new[]{"優先顯示中文翻譯","Prefer Chinese translation","中国語訳を優先"},
            ["时间校准"]=new[]{"時間校準","Timing","タイミング"},
            ["标准"]=new[]{"標準","Default","標準"},
            ["提前 {0} 秒"]=new[]{"提前 {0} 秒","{0} s earlier","{0} 秒早く"},
            ["延后 {0} 秒"]=new[]{"延後 {0} 秒","{0} s later","{0} 秒遅く"},
            ["恢复默认值"]=new[]{"還原預設值","Reset to default","初期値に戻す"},
            ["减小"]=new[]{"減少","Decrease","小さく"},
            ["增大"]=new[]{"增加","Increase","大きく"},
            ["导入歌词"]=new[]{"匯入歌詞","Import lyrics","歌詞を読み込む"},
            ["重新匹配"]=new[]{"重新比對","Find lyrics","再検索"},
            ["联网补充歌词"]=new[]{"連網補齊歌詞","Online lyric search","歌詞をオンライン検索"},
            ["歌词文件"]=new[]{"歌詞檔案","Lyric file","歌詞ファイル"},
            ["取消关联"]=new[]{"取消連結","Unlink file","関連付けを解除"},
            ["字号"]=new[]{"字級","Font size","文字サイズ"},
            ["界面语言 / Language"]=new[]{"介面語言 / Language","Language","表示言語 / Language"},
            ["时间校准  ·  标准"]=new[]{"時間校準  ·  標準","Timing  ·  Default","タイミング  ·  標準"},
            ["歌词提前 {0} 秒"]=new[]{"歌詞提前 {0} 秒","Lyrics {0} s earlier","歌詞を {0} 秒早く"},
            ["歌词延后 {0} 秒"]=new[]{"歌詞延後 {0} 秒","Lyrics {0} s later","歌詞を {0} 秒遅く"},
            ["提前 0.25 秒"]=new[]{"提前 0.25 秒","0.25 s earlier","0.25 秒早く"},
            ["延后 0.25 秒"]=new[]{"延後 0.25 秒","0.25 s later","0.25 秒遅く"},
            ["恢复标准时间"]=new[]{"還原標準時間","Reset timing","標準に戻す"},
            ["为本曲导入歌词…"]=new[]{"為這首歌匯入歌詞…","Import lyrics for this song…","この曲の歌詞を読み込む…"},
            ["为《{0}》选择同步歌词"]=new[]{"為《{0}》選擇同步歌詞","Select synced lyrics for “{0}”","「{0}」の同期歌詞を選択"},
            ["同步歌词"]=new[]{"同步歌詞","Synced lyrics","同期歌詞"},
            ["文件中没有读到有效的时间戳。请选择 LRC 或 TTML 同步歌词。"]=new[]{"檔案中沒有有效的時間戳記。請選擇 LRC 或 TTML 同步歌詞。","No valid timestamps found. Choose a synced LRC or TTML file.","有効なタイムスタンプがありません。同期済みの LRC または TTML を選択してください。"},
            ["取消本曲的文件关联"]=new[]{"移除這首歌的檔案連結","Unlink this lyric file","歌詞ファイルの関連付けを解除"},
            ["重新匹配歌词"]=new[]{"重新比對歌詞","Find lyrics again","歌詞を再検索"},
            ["允许联网补歌词"]=new[]{"允許連網補齊歌詞","Look up missing lyrics online","不足した歌詞をオンラインで検索"},
            ["仅使用歌名和歌手向 Apple、酷狗音乐、网易云音乐或 AMLL 查询"]=new[]{"僅以歌名和歌手向 Apple、酷狗音樂、網易雲音樂或 AMLL 查詢","Search Apple, Kugou Music, NetEase Music or AMLL by title and artist only.","曲名とアーティスト名のみを使い Apple、Kugou Music、NetEase Music、AMLL で検索します"},
            ["允许联网查询歌名和歌手"]=new[]{"允許連網查詢歌名和歌手","Online search by title and artist is on","曲名とアーティスト名で検索します"},
            ["已切换到本机歌词"]=new[]{"已切換至本機歌詞","Using local lyrics only","端末内の歌詞のみ使用します"},
            ["本地文件"]=new[]{"本機檔案","Local file","ローカルファイル"},
            ["酷狗音乐"]=new[]{"酷狗音樂","Kugou Music","Kugou Music"},
            ["部分逐字"]=new[]{"部分逐字","Partial word timing","一部のみ単語同期"},
            ["网易云音乐"]=new[]{"網易雲音樂","NetEase Music","NetEase Music"},
            ["逐字时间"]=new[]{"逐字時間","Word timing","単語ごとに同期"},
            ["估算扫色"]=new[]{"估算進度","Estimated timing","推定タイミング"},
            ["高亮已关"]=new[]{"醒目顯示已關閉","Highlighting off","強調表示オフ"},
            ["请在 Apple Music 打开歌词，或右键导入 LRC"]=new[]{"請在 Apple Music 開啟歌詞，或按右鍵匯入 LRC","Open lyrics in Apple Music or right-click to import an LRC file","Apple Music で歌詞を開くか、右クリックで LRC を読み込んでください"},
            ["联网失败，右键重试或导入 LRC"]=new[]{"連線失敗，按右鍵重試或匯入 LRC","Offline. Right-click to retry or import an LRC file","接続できません。右クリックで再試行または LRC を読み込んでください"},
            ["暂无同步歌词，可打开苹果音乐歌词或右键导入 LRC"]=new[]{"尚無同步歌詞，可開啟 Apple Music 歌詞或按右鍵匯入 LRC","No synced lyrics. Open Apple Music lyrics or right-click to import an LRC file","同期歌詞がありません。Apple Music で歌詞を開くか、右クリックで LRC を読み込んでください"},
            ["暂时无法读取歌词，右键重试"]=new[]{"暫時無法讀取歌詞，按右鍵重試","Couldn’t load lyrics. Right-click to retry","歌詞を取得できません。右クリックで再試行してください"},
            ["设置未能保存"]=new[]{"無法儲存設定","Couldn’t save settings","設定を保存できませんでした"},
            ["已锁定  ·  单击托盘图标或重开快捷方式解锁"]=new[]{"已鎖定  ·  按一下系統匣圖示或重開捷徑解鎖","Locked  ·  Click the tray icon or reopen the shortcut to unlock","ロック中  ·  トレイのアイコンかショートカットで解除"},
            ["单击显示并解锁，右键设置"]=new[]{"按一下顯示並解鎖，按右鍵設定","Click to unlock · Right-click for menu","クリックで解除、右クリックで設定"},
            ["等待播放"]=new[]{"等待播放","Ready","再生待ち"},
            ["正在匹配"]=new[]{"正在比對","Searching","検索中"},
            ["正在匹配歌词…"]=new[]{"正在比對歌詞…","Finding lyrics…","歌詞を検索中…"},
            ["暂无同步歌词"]=new[]{"尚無同步歌詞","No synced lyrics","同期歌詞なし"},
            ["已暂停"]=new[]{"已暫停","Paused","一時停止"}
        };
        public static string Text(string key,string code)
        {
            int col=Array.IndexOf(Codes,code);
            return col>0 && key!=null && Strings.TryGetValue(key,out var row)?row[col-1]:key;
        }
    }
}
