using Codeer.LowCode.Blazor.SeleniumDrivers;
using OpenQA.Selenium;
using Selenium.StandardControls;
using Selenium.StandardControls.PageObjectUtility;
using Selenium.StandardControls.TestAssistant.GeneratorToolKit;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.PageObject
{
    //実機のシナリオで Example/Design の写しに足すモジュール (Live/LiveCase.mod.json)
    public class LiveCaseDetailLayout : ComponentBase
    {
        public TextFieldDriver Code => this.GetField("Code").Wait();
        public TextFieldDriver Category => this.GetField("Category").Wait();
        public NumberFieldDriver Quantity => this.GetField("Quantity").Wait();
        public SubmitButtonFieldDriver SubmitButton => this.GetField("SubmitButton").Wait();

        public LiveCaseDetailLayout(IWebElement element) : base(element) { }

        public static implicit operator LiveCaseDetailLayout(ElementFinder finder) => finder.Find<LiveCaseDetailLayout>();
    }

    public class LiveCaseListLayout : ListLayoutBase
    {
        public TextFieldDriver Code => this.GetField("Code").Wait();
        public TextFieldDriver Category => this.GetField("Category").Wait();
        public NumberFieldDriver Quantity => this.GetField("Quantity").Wait();
        public IWebElement Files => this.GetField("Files").Wait().Find();

        public LiveCaseListLayout(IWebElement element) : base(element) { }

        public static implicit operator LiveCaseListLayout(ElementFinder finder) => finder.Find<LiveCaseListLayout>();
    }

    public class LiveCaseSearchLayout : ComponentBase
    {
        public TextFieldSearchDriver Code => this.GetField("Code").Wait();
        public TextFieldSearchDriver Category => this.GetField("Category").Wait();

        public LiveCaseSearchLayout(IWebElement element) : base(element) { }

        public static implicit operator LiveCaseSearchLayout(ElementFinder finder) => finder.Find<LiveCaseSearchLayout>();
    }

    public class LiveCaseDetailPage : DetailPage<LiveCaseDetailLayout>
    {
        public LiveCaseDetailPage(IWebDriver driver) : base(driver) { }
    }

    public class LiveCaseListPage : ListPage<LiveCaseListLayout, LiveCaseSearchLayout>
    {
        public LiveCaseListPage(IWebDriver driver) : base(driver) { }
    }

    public static class LiveCasePageExtensions
    {
        [PageObjectIdentify(UrlCompareType.Contains, "/LiveCase/")]
        public static LiveCaseDetailPage AttachLiveCaseDetailPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.Contains, "/LiveCase/");
            return new LiveCaseDetailPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.IgnoreQueryEndsWith, "/LiveCase")]
        public static LiveCaseListPage AttachLiveCaseListPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.IgnoreQueryEndsWith, "/LiveCase");
            return new LiveCaseListPage(driver);
        }
    }
}
