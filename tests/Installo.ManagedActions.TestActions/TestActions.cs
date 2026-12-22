using Installo.ManagedActions;

namespace Installo.ManagedActions.TestActions;

/// <summary>Custom actions for the end to end tests.</summary>
public static class TestActions
{
    /// <summary>Reads INPUT, formats a value and writes RESULT (immediate).</summary>
    public static ActionResult Echo(Session session)
    {
        session.Log("TestActions.Echo running");
        session["RESULT"] = $"{session["INPUT"]}|{session.Format("[ProductName]")}|{session.EvaluateCondition("INPUT = \"hi\"")}";
        return ActionResult.Success;
    }

    /// <summary>Copies its CustomActionData and flags into RESULT (used through the deferred runner).</summary>
    public static ActionResult ReadData(Session session)
    {
        session.Log($"deferred={session.IsDeferred}");
        session["RESULT"] = $"{session.GetData("A")}|{session.GetData("B")}|{session.IsDeferred}";
        return ActionResult.Success;
    }

    /// <summary>Throws, so the action fails.</summary>
    public static ActionResult Throws(Session session) => throw new InvalidOperationException("boom");

    /// <summary>Never returns and never calls the session, so the installer has to stop it.</summary>
    public static ActionResult Hang(Session session)
    {
        Thread.Sleep(Timeout.Infinite);
        return ActionResult.Success;
    }

    /// <summary>Returns user exit.</summary>
    public static ActionResult Cancel(Session session) => ActionResult.UserExit;
}
