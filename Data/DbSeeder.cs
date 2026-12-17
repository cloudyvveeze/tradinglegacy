using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace TradingLegacy.Data;
public static class DbSeeder
{
 public static async Task SeedAsync(IServiceProvider sp)
 {
  using var scope=sp.CreateScope();var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();await db.Database.EnsureCreatedAsync();
  var roles=scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
  foreach(var r in new[]{"SuperAdmin","Admin","User"})if(!await roles.RoleExistsAsync(r))await roles.CreateAsync(new IdentityRole(r));
  if(!await db.SubscriptionPlans.AnyAsync()){
   db.SubscriptionPlans.AddRange(new SubscriptionPlan{Tier=PlanTier.Free,Name="TradingLegacy Free",PriceRub=0,DailySignalLimit=5,MaxExchangeAccounts=1,AllowAddons=false,AllowLiveMode=false},
   new SubscriptionPlan{Tier=PlanTier.Plus,Name="TradingLegacy+",PriceRub=59,DailySignalLimit=20,MaxExchangeAccounts=1,AllowAddons=true,AllowLiveMode=true},
   new SubscriptionPlan{Tier=PlanTier.Prime,Name="TradingLegacy Prime",PriceRub=119,DailySignalLimit=-1,MaxExchangeAccounts=-1,AllowAddons=true,AllowLiveMode=true});await db.SaveChangesAsync();
  }
  var cfg=scope.ServiceProvider.GetRequiredService<IConfiguration>();var email=cfg["AdminSeed:Email"];var password=cfg["AdminSeed:Password"];
  if(!string.IsNullOrWhiteSpace(email)&&!string.IsNullOrWhiteSpace(password)){
   var users=scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();var user=await users.FindByEmailAsync(email);
   if(user is null){user=new AppUser{UserName=email,Email=email,EmailConfirmed=true};var created=await users.CreateAsync(user,password);if(!created.Succeeded)throw new InvalidOperationException("AdminSeed user creation failed: "+string.Join("; ",created.Errors.Select(x=>x.Code)));}
   if(!await users.IsInRoleAsync(user,"SuperAdmin"))await users.AddToRoleAsync(user,"SuperAdmin");
   var prime=await db.SubscriptionPlans.SingleAsync(x=>x.Tier==PlanTier.Prime);
   if(!await db.UserSubscriptions.AnyAsync(x=>x.UserId==user.Id))db.UserSubscriptions.Add(new UserSubscription{UserId=user.Id,PlanId=prime.Id});
   if(!await db.UserStrategySettings.AnyAsync(x=>x.UserId==user.Id))db.UserStrategySettings.Add(new UserStrategySettings{UserId=user.Id});
   if(!await db.UserRiskSettings.AnyAsync(x=>x.UserId==user.Id))db.UserRiskSettings.Add(new UserRiskSettings{UserId=user.Id});
   if(!await db.UserTradingSettings.AnyAsync(x=>x.UserId==user.Id))db.UserTradingSettings.Add(new UserTradingSettings{UserId=user.Id});
   if(!await db.UserFeatureEntitlements.AnyAsync(x=>x.UserId==user.Id))db.UserFeatureEntitlements.Add(new UserFeatureEntitlements{UserId=user.Id});
   await db.SaveChangesAsync();
  }
 }
}
