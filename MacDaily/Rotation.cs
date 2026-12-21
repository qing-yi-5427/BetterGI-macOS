using BetterGenshinImpact.GameTask.AutoFight.Script;
using OpenCvSharp;
internal static partial class Lab {
 /// <summary>本地队伍策略。可选主攻位从 1 开始，侧闪时间以切人后的毫秒数计。</summary>
 sealed record TeamConfig(string[] Slots,string File,string Strategy,int MainSlot=0,int[] DodgeMs=null,bool SwitchSavedParty=false);
 /// <summary>每次实际出战前再次读取设置，避免配置在预览期间发生变化。</summary>
 static string TeamFile=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
     "Library/Application Support/BetterGI-Daily/team.json");
 /// <summary>只使用用户提供的队伍和策略。</summary>
 static readonly Lazy<TeamConfig> Team = new(()=>{
    var file=TeamFile;
    var value=System.Text.Json.JsonSerializer.Deserialize<TeamConfig>(File.ReadAllText(file));
    Need(value!=null && value.Slots.Length==4 && value.Slots.Distinct().Count()==4 &&
         Path.GetFileName(value.File)==value.File && value.File.EndsWith(".txt"),"战斗配置无效");
    Need(value.MainSlot is >=0 and <=4 && (value.DodgeMs==null ||
         (value.MainSlot>0 && value.DodgeMs.Length<=20 && value.DodgeMs.All(t=>t>0 && t<300000)
         && value.DodgeMs.SequenceEqual(value.DodgeMs.Order().Distinct()))),"侧闪配置无效");
    return value;
 });
 static string[] Slots=>Team.Value.Slots;
 static string TeamPath => Path.GetFullPath(Path.Combine("User","AutoFight",Team.Value.File));

 // 校验实际传给 AutoFightTask 的解析结果，禁止退回部分匹配或通用队伍。
 static bool CorrectRotation(string strategy){
   var script=CombatScriptParser.ParseContext(strategy);
   return script.CombatCommands.Count>0 && script.AvatarNames.SetEquals(Slots);
 }
 static string FixedStrategy(){
   var text=Team.Value.Strategy;
   Need(CorrectRotation(text),"战斗配置解析失败");
   return text;
 }
 static string ValidateTeamFile(string path,bool restore){
   var reference=FixedStrategy();
   if(!File.Exists(path)&&restore){
     Directory.CreateDirectory(Path.GetDirectoryName(path)!);
     var tmp=path+"."+Guid.NewGuid()+".tmp";
     try{File.WriteAllText(tmp,reference);File.Move(tmp,path);}
     finally{File.Delete(tmp);}
     if(path==TeamPath)Console.WriteLine("已从战斗配置恢复缺失的队伍文件");
   }
   var text=File.ReadAllText(path);
   string Actions(string s)=>string.Join("\n",s.Split('\n').Select(x=>x.Trim()).Where(x=>x!=""&&!x.StartsWith("//")));
   Need(Actions(text)==Actions(reference)&&CorrectRotation(text),"培养队策略与已验证轮换不符，保留文件并停止战斗");
   if(path==TeamPath)Console.WriteLine("已核对战斗配置与实际轮换");
   return path;
 }
 // 大招动画时血条短暂隐藏，不判作脱战或停止掉血。
 sealed class Progress {
   int mark=240, quiet=0;
   public bool Seen {get;private set;}
   public int Missing {get;private set;}
   public bool Advance(int bar){
     if(bar<=2){Missing++;return false;}
     Seen=true;Missing=0;
     if(bar<mark-3){mark=bar;quiet=0;}
     else if(++quiet>=10){quiet=0;return true;}
     return false;
   }
 }
 static bool VerifiedReward((int resin,int owned) before,(int resin,int owned) after)
    =>after.owned>before.owned && before.resin-after.resin is 39 or 40;
 static bool NeedBoss((int resin,int owned) s,int goal)=>s.owned>=0 && s.owned<goal && s.resin is >=40 and <=200;
 static bool OriginalOnly(string dialog)=>!dialog.Contains("补充")&&!dialog.Contains("购买")&&
   dialog.Contains("消耗40个原粹树脂")&&dialog.Contains("激活")&&
   Find(dialog,"使用原粹树脂",out _,out _,419,354,553,402);
}
