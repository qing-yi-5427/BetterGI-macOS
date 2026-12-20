using System.Text.Json;
using BetterGenshinImpact.Mac.Services;
internal static partial class Lab {
 // 客户端按运行时段冻结配置，独立维护入口只读取当前用户配置。
 static MacFlow _profile;
 static MacFlow Profile {
   get {
     if (_profile!=null) return _profile;
     MacFlow p;
     if(Environment.GetEnvironmentVariable("BGI_FLOW") is string raw)
        p=JsonSerializer.Deserialize<MacFlow>(raw)??throw new InvalidDataException("一条龙配置为空");
     else {
        Need(Environment.GetEnvironmentVariable("BGI_CLIENT_RUN")==null,"缺少一条龙快照");
        var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Library/Application Support/BetterGI-Daily/flows.json");
        Need(File.Exists(path),"没有用户配置");
        p=OneDragonPlans.Load(path).Current;
     }
     p.Validate();
     return _profile=p;
   }
 }
 static string TaskId(string name){
    string id=Environment.GetEnvironmentVariable("BGI_TASK_ID") ??
       Profile.TaskOrder.Single(k=>Profile.TaskDefinitions[k]==name && Profile.TaskEnabledList[k]);
    Need(Profile.TaskDefinitions.GetValueOrDefault(id)==name && Profile.TaskEnabledList[id],"任务未启用或与配置不符");
    return id;
 }
 static MacTaskSettings Settings(string name)=>Profile.Options[TaskId(name)];
 static string checkedBoss;
 static string BossId=>checkedBoss??TaskId("自动首领讨伐");
 static GuideRoute Boss=>Profile.ResolveBoss(BossId);
 static int Goal=>Profile.Options[BossId].BossTarget;
 static GuideRoute Artifact(string name)=>Profile.ArtifactRoutes.Single(r=>r.Name==name);
}
