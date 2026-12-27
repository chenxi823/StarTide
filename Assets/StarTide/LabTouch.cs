using System;
using System.Globalization;
using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        // Keep the six belt slots together. Other categories use five larger
        // rows, with a separate second page when needed. Keyboard navigation
        // and touch share the same absolute row index.
        int MobileRowsPerPage => _labGroup==9 || _labGroup==12 ? 6 : 5;
        int MobilePageCount => (LabRows.Length + MobileRowsPerPage - 1) / MobileRowsPerPage;
        int MobileFirstRow => _labRow / MobileRowsPerPage * MobileRowsPerPage;
        int MobileLastRow => Math.Min(MobileFirstRow+MobileRowsPerPage,LabRows.Length);
        bool MobileGlobalPage => LabRows[MobileFirstRow].global; // Team fields precede globals.
        Rect LabPageTab(int page)
        {
            float step = 126f / MobilePageCount;
            return new Rect(331+page*step,58,step-4,43);
        }
        Rect MobileLine(int row)
        {
            float pitch=MobileRowsPerPage==6 ? 44 : 53;
            return new Rect(228,106+(row-MobileFirstRow)*pitch,606,pitch-4);
        }
        Rect MobileTrack(int row)
        {
            var line=MobileLine(row);
            return new Rect(389,line.y,200,line.height);
        }
        static Rect MobileStep(Rect line,bool plus) => new(plus?786:602,line.y,48,line.height);
        static Rect MobileValue(Rect line) => new(654,line.y,128,line.height);
        static Rect MobileChoice(Rect line,LabOption o,int index)
        {
            float x=o.toggle ? 584 : 380;
            float w=(line.xMax-x+4)/(o.toggle ? 2 : o.spec.choices.Length);
            return new Rect(x+w*index,line.y,w-4,line.height);
        }

        void TouchLabOptions()
        {
            bool Hit(Rect r) => r.Contains(_pointer);
            if (MobilePageCount>1)
                for (int i=0;i<MobilePageCount;i++)
                    if (Hit(LabPageTab(i))) { _labRow=i*MobileRowsPerPage; _labToast=null; return; }
            if (!MobileGlobalPage)
                for (int i=0;i<5;i++)
                    if (Hit(Scope(i))) { _labTeam=i-1; _labToast=null; return; }
            for (int i=MobileFirstRow;i<MobileLastRow;i++)
            {
                Rect line=MobileLine(i);
                if (!Hit(line)) continue;
                _labRow=i;
                _labToast=null;
                LabOption o=LabRows[i];
                if (o.Discrete)
                {
                    int count=o.toggle ? 2 : o.spec.choices.Length;
                    for (int j=0;j<count;j++)
                        if (Hit(MobileChoice(line,o,j))) { SetLabValue(o,o.spec.min+j); return; }
                }
                else if (Hit(MobileStep(line,false))) LabStep(o,-1);
                else if (Hit(MobileStep(line,true))) LabStep(o,1);
                else if (Hit(MobileValue(line))) BeginLabInput(o);
                else
                {
                    var track=MobileTrack(i);
                    // Extend the hit area past both endpoints so thumbs can
                    // reliably reach the first and last slider values.
                    if (_pointer.x>=track.x-11 && _pointer.x<track.xMax+11)
                    {
                        _labDrag=o;
                        SetLabValue(o,o.At((_pointer.x-track.x)/track.width));
                    }
                }
                return;
            }
        }

        void DrawMobileLab()
        {
            if (_labEdit!=null) { DrawLabKeypad(); return; }
            Box(new Rect(8,6,836,468),new Color(.008f,.026f,.065f,.965f));
            Box(new Rect(8,6,836,1),Fade(Gold,.79f));
            Box(new Rect(8,52,836,1),Fade(Mist,.22f));
            Box(new Rect(8,411,836,1),Fade(Mist,.22f));
            Box(new Rect(219,53,1,358),Fade(Mist,.22f));
            Spark(85,6,20,Gold);
            Word(new Rect(16,10,196,39),"宇宙实验室",19.4f,Gold,true);
            LabText(new Rect(232,10,254,39),"当前方案    /    "+_labName,13.4f,Pearl,true);
            Word(new Rect(479,10,236,39),"仅对从这里开始的实验生效",12.2f,Mist,false,TextAnchor.MiddleRight);
            LabButton(LabBack,"返回");
            for (int i=0;i<Archive;i++) LabButton(Category(i),LabGroups[i],_labGroup==i,Gold);

            LabText(new Rect(232,58,96,_labGroup==Archive?29:43),LabGroups[_labGroup],15.4f,Pearl,true);
            string help;
            if (_labGroup==0)
            {
                Word(new Rect(377,58,454,43),"点选预设替换整套规则，随后可分项修改",12.4f,Mist,false,TextAnchor.MiddleRight);
                for (int i=0;i<LabPresets.Names.Length;i++) DrawPreset(i);
                help="点击左侧分类调整规则，也可以在右下角选择观战或亲自指挥。";
            }
            else if (_labGroup==Archive)
            {
                DrawLabArchive();
                help="配置码包含全部规则。导入会替换当前方案，已保存的预设保持不变。";
            }
            else
            {
                if (MobilePageCount>1)
                    for (int i=0;i<MobilePageCount;i++)
                        LabButton(LabPageTab(i),MobilePageCount==2 ? (i==0?"第1页":"第2页") : (i+1).ToString(),
                            MobileFirstRow==i*MobileRowsPerPage);
                if (MobileGlobalPage)
                    Word(new Rect(465,58,366,43),_labGroup==9 ? "全局设置    /    六格技能从左到右排列" : "全局设置    /    对所有阵营生效",
                        12.4f,Mist,false,TextAnchor.MiddleRight);
                else for (int i=0;i<5;i++)
                    LabButton(Scope(i),i==0?"全部阵营":Sides[i-1],_labTeam==i-1,i==0?Frost:SideColors[i-1]);
                for (int i=MobileFirstRow;i<MobileLastRow;i++) DrawMobileLine(i);
                help=LabRows[_labRow].spec.hint;
                if (help.Length==0) help=_labGroup switch
                {
                    9 => "六格可重复选择。第 2 页可调整洗牌和移动速度。",
                    10 => "等权时按落点释放，禁用项重抽。权重不同则随机抽取，全部为 0 时不释放。",
                    _ => "拖动滑条调整，轻点数字直接输入。标有「全局」的选项对所有阵营生效。"
                };
            }
            bool notice=!string.IsNullOrEmpty(_labToast) && Time.unscaledTime<_labUntil;
            Box(new Rect(228,373,606,31),Fade(notice?Gold:Frost,.069f));
            LabText(new Rect(237,373,588,31),notice?_labToast:help,12.2f,notice?Gold:Mist);
            LabButton(LabReset,"恢复默认");
            LabButton(LabRandom,"随机参数",false,Gold);
            LabButton(LabLibrary,LabGroups[Archive],_labGroup==Archive,Gold);
            Word(new Rect(400,419,80,46),"本局身份",12.3f,Mist);
            LabButton(LabPilot,_labPilot<0?"自动观战":Sides[_labPilot]+"指挥官",true,_labPilot<0?Frost:SideColors[_labPilot]);
            Arrow(LabPilot.x+15,LabPilot.center.y,-1,Pearl);
            Arrow(LabPilot.xMax-15,LabPilot.center.y,1,Pearl);
            RailButton(LabLaunch,"开始实验",true);
        }

        void DrawMobileLine(int i)
        {
            var line=MobileLine(i);
            LabOption o=LabRows[i];
            bool mixed=o.Mixed(_labDraft,_labTeam);
            double n=o.Read(_labDraft,_labTeam);
            bool focused=i==_labRow;
            Color accent=o.global || _labTeam<0 ? Frost : SideColors[_labTeam];
            Box(line,Fade(accent,focused?.096f:.035f));
            if (focused) Box(new Rect(line.x,line.y,2,line.height),accent);
            LabText(new Rect(239,line.y,101,line.height),o.spec.label,13.2f,focused?accent:Pearl,focused);
            if (o.global && !MobileGlobalPage) Word(new Rect(342,line.y,34,line.height),"全局",11.6f,Frost);
            if (o.Discrete)
            {
                if (mixed) Word(new Rect(337,line.y,39,line.height),"分队",11.6f,Mist);
                int count=o.toggle ? 2 : o.spec.choices.Length;
                for (int j=0;j<count;j++)
                {
                    string label=o.toggle ? (j==0?"关闭":"开启") : o.spec.choices[j];
                    LabButton(MobileChoice(line,o,j),label,!mixed && n==o.spec.min+j,accent);
                }
                return;
            }

            var track=MobileTrack(i);
            float x=track.x,y=track.center.y;
            Box(new Rect(x,y-2,track.width,4),Fade(Mist,.24f));
            if (!mixed)
            {
                float w=track.width*o.Position(n);
                if (w>0) Box(new Rect(x,y-2,w,4),Fade(accent,.82f));
                Box(new Rect(x+w-4,y-9,8,18),accent);
            }
            LabButton(MobileStep(line,false),"－",false,accent);
            LabButton(MobileStep(line,true),"＋",false,accent);
            Rect value=MobileValue(line);
            Box(value,Midnight);
            Box(new Rect(value.x,value.yMax-1,value.width,1),Fade(accent,.54f));
            string text=mixed ? "各方不同" : o.Display(n);
            Word(value,text,text.Length>13?11.4f:13.3f,mixed?Mist:accent,true);
        }

        static readonly string[] LabKeys = {
            "7","8","9","/","K","退格",
            "4","5","6","e","M","清空",
            "1","2","3","%","B","复制",
            "-","0",".","+","T","粘贴"
        };
        static Rect LabKey(int index) => new(123+index%6*102,158+index/6*59,96,53);
        static readonly Rect KeypadValue=new(123,62,606,52);
        static readonly Rect KeypadCancel=new(123,401,298,52);
        static readonly Rect KeypadApply=new(431,401,298,52);

        void UpdateLabKeypad(bool enter,bool click)
        {
            if (enter) { CommitLabInput(); return; }
            if (!click) return;
            if (KeypadCancel.Contains(_pointer)) { _labEdit=null; _labToast=null; return; }
            if (KeypadApply.Contains(_pointer)) { CommitLabInput(); return; }
            if (KeypadValue.Contains(_pointer)) { _labReplace=!_labReplace; _labToast=null; return; }
            for (int i=0;i<LabKeys.Length;i++)
            {
                if (!LabKey(i).Contains(_pointer)) continue;
                string key=LabKeys[i];
                if (key=="%" && !_labEdit.Percent) return;
                switch (key)
                {
                    case "退格": AppendLabText("\b"); break;
                    case "清空": _labReplace=true; AppendLabText("\b"); break;
                    case "复制":
                        if (_labInput.Length==0) return;
                        GUIUtility.systemCopyBuffer=_labInput;
                        Toast("已复制输入内容");
                        break;
                    case "粘贴":
                        string s=GUIUtility.systemCopyBuffer?.Trim();
                        if (string.IsNullOrEmpty(s)) { Toast("剪贴板为空"); return; }
                        if (s.Length<=LabOption.MaxInputLength)
                            foreach (char c in s)
                                if (c!=' ' && LabNumberChars.IndexOf(c)<0)
                                { Toast("剪贴板中包含无效字符"); return; }
                        PasteLabText(s);
                        break;
                    default: AppendLabText(key); break;
                }
                return;
            }
        }

        void DrawLabKeypad()
        {
            var o=_labEdit;
            Box(new Rect(106,11,640,458),new Color(.008f,.026f,.065f,.986f));
            Box(new Rect(106,11,640,1),Gold);
            string scope=o.global ? "全局" : _labTeam<0 ? "全部阵营" : Sides[_labTeam];
            LabText(new Rect(124,16,320,43),o.spec.label+"    /    "+scope,17.3f,Gold,true);
            string bounds=(o.spec.min*o.Scale).ToString("G5",CultureInfo.InvariantCulture)+" ~ "+
                          (o.spec.max*o.Scale).ToString("G5",CultureInfo.InvariantCulture)+o.spec.unit;
            Word(new Rect(444,16,284,43),(o.integer?"整数  ":"范围  ")+bounds,13.4f,Mist,false,TextAnchor.MiddleRight);
            Box(KeypadValue,Fade(_labReplace?Gold:Frost,.14f));
            string shown=_labInput;
            // A pasted run of wide characters such as '%' or 'm' must fit
            // without clipping the adjacent controls. Parse the full string.
            if (shown.Length>34) shown=shown.Substring(0,9)+"…"+shown.Substring(shown.Length-22);
            if (!_labReplace && Time.unscaledTime%1<.5f) shown+="|";
            Word(KeypadValue,shown,shown.Length>27?17.2f:21.5f,_labReplace?Gold:Pearl,true);
            bool notice=!string.IsNullOrEmpty(_labToast) && Time.unscaledTime<_labUntil;
            bool valid=o.TryParse(_labInput,out double value);
            string preview;
            if (notice) preview=_labToast;
            else if (!_labEdited && o.Mixed(_labDraft,_labTeam)) preview="各方不同，修改后将应用到全部阵营";
            else if (_labInput.Length==0) preview=o.Percent ? "输入 50、50% 或 1/2 均表示 50%" : "可输入 1e20、500K 或 1/2400";
            else preview=valid?"预览    "+o.Display(value):"请检查输入格式和数值范围";
            LabText(new Rect(124,116,345,36),preview,12.8f,notice || !valid?Gold:Frost);
            Word(new Rect(472,116,256,36),_labReplace?"已全选，点数字框可取消全选":"点数字框全选",12.4f,Mist,false,TextAnchor.MiddleRight);
            for (int i=0;i<LabKeys.Length;i++)
            {
                string key=LabKeys[i];
                Rect r=LabKey(i);
                bool disabled=key=="%" && !o.Percent;
                Color c=i%6<3 ? Pearl : i%6==5 ? Gold : Frost;
                Box(r,Fade(c,disabled?.026f:PointerHeld && r.Contains(_pointer)?.28f:.092f));
                Box(new Rect(r.x,r.yMax-1,r.width,1),Fade(c,disabled?.06f:.3f));
                Word(r,key,key.Length>1?15f:19.6f,disabled?Fade(c,.29f):c,true);
            }
            LabButton(KeypadCancel,"取消");
            RailButton(KeypadApply,"确认",true);
        }
    }
}
