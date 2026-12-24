using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace GevitasZeiterfassung.Pages;

/// <summary>Wer noch das Startpasswort benutzt, muss überall zuerst ein eigenes festlegen.</summary>
public class StartpasswortFilter : IPageFilter
{
    public void OnPageHandlerSelected(PageHandlerSelectedContext context)
    {
    }

    public void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        if (UserService.MussPasswortAendern(context.HttpContext.User)
            && context.ActionDescriptor.ViewEnginePath is not ("/Einstellungen" or "/Login" or "/Error"))
        {
            context.Result = new RedirectToPageResult("/Einstellungen");
        }
    }

    public void OnPageHandlerExecuted(PageHandlerExecutedContext context)
    {
    }
}
