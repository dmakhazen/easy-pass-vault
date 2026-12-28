namespace EasyPassVault.Core;

public enum IntroductionStep { Save, Files, Copy, Anywhere, Ready, Look }

/// <summary>
/// What is told when a vault is opened for the first time (window-onboarding-final.html). Only what is really on is told of: the
/// steps depend on the settings and on the format of the vault.
/// </summary>
/// <param name="PastFiles">How many previous files stay in the folder.</param>
public sealed record Introduction(IReadOnlyList<IntroductionStep> Steps, int PastFiles, bool History, bool Basket, bool FolderColours)
{
    public static Introduction For(WindowLayout layout, VaultFeatures features)
    {
        // A file of the former format has neither versions nor previous files, neither history nor trash, whatever the settings say.
        bool files = features.Versions && layout is { VersionInFileName: true, KeepPastFiles: true };
        bool history = features.History && layout.KeepHistory, basket = features.Basket && (layout.BasketDays ?? WindowLayout.DefaultBasketDays) > 0;
        List<IntroductionStep> steps = [IntroductionStep.Save];
        if (files) steps.Add(IntroductionStep.Files);
        if (!layout.KeepCopy) steps.Add(IntroductionStep.Copy);
        steps.Add(IntroductionStep.Anywhere);
        steps.Add(history || basket ? IntroductionStep.Ready : IntroductionStep.Look);
        return new(steps, files ? layout.PastFiles : 0, history, basket, features.FolderLooks);
    }
}
