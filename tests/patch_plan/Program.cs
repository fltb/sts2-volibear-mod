using Volibear.Core;

PatchPlan.Begin();
if (PatchPlan.Ready) throw new Exception("plan starts unavailable");
PatchPlan.Commit();
if (!PatchPlan.Ready) throw new Exception("committed plan is not ready");
try
{
    PatchPlan.Commit();
    throw new Exception("double commit was accepted");
}
catch (InvalidOperationException) { }
PatchPlan.Fail();
if (PatchPlan.Ready) throw new Exception("failed plan remained ready");
Console.WriteLine("PATCH_PLAN_PASS checks=3");
