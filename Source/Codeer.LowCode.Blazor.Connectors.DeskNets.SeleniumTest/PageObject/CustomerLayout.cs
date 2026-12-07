using Codeer.LowCode.Blazor.SeleniumDrivers;
using OpenQA.Selenium;
using Selenium.StandardControls;
using Selenium.StandardControls.PageObjectUtility;
using Selenium.StandardControls.TestAssistant.GeneratorToolKit;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.PageObject
{
    //顧客 (Example/Design/Modules/Customer.mod.json)
    public class CustomerDetailLayout : ComponentBase
    {
        public TextFieldDriver Code => this.GetField("Code").Wait();
        public TextFieldDriver CustomerName => this.GetField("CustomerName").Wait();
        public SelectFieldDriver Category => this.GetField("Category").Wait();
        public SelectFieldDriver Rank => this.GetField("Rank").Wait();
        public NumberFieldDriver CreditLimit => this.GetField("CreditLimit").Wait();
        public DateFieldDriver Since => this.GetField("Since").Wait();
        public SubmitButtonFieldDriver SubmitButton => this.GetField("SubmitButton").Wait();

        public CustomerDetailLayout(IWebElement element) : base(element) { }

        public static implicit operator CustomerDetailLayout(ElementFinder finder) => finder.Find<CustomerDetailLayout>();
    }

    public class CustomerListLayout : ListLayoutBase
    {
        public TextFieldDriver Code => this.GetField("Code").Wait();
        public TextFieldDriver CustomerName => this.GetField("CustomerName").Wait();
        public SelectFieldDriver Category => this.GetField("Category").Wait();
        public SelectFieldDriver Rank => this.GetField("Rank").Wait();
        public NumberFieldDriver CreditLimit => this.GetField("CreditLimit").Wait();

        public CustomerListLayout(IWebElement element) : base(element) { }

        public static implicit operator CustomerListLayout(ElementFinder finder) => finder.Find<CustomerListLayout>();
    }

    public class CustomerSearchLayout : ComponentBase
    {
        public TextFieldSearchDriver CustomerName => this.GetField("CustomerName").Wait();
        public SelectFieldSearchDriver Category => this.GetField("Category").Wait();

        public CustomerSearchLayout(IWebElement element) : base(element) { }

        public static implicit operator CustomerSearchLayout(ElementFinder finder) => finder.Find<CustomerSearchLayout>();
    }

    public class CustomerDetailPage : DetailPage<CustomerDetailLayout>
    {
        public CustomerDetailPage(IWebDriver driver) : base(driver) { }
    }

    public class CustomerListPage : ListPage<CustomerListLayout, CustomerSearchLayout>
    {
        public CustomerListPage(IWebDriver driver) : base(driver) { }
    }

    public static class CustomerPageExtensions
    {
        [PageObjectIdentify(UrlCompareType.Contains, "/Customer/")]
        public static CustomerDetailPage AttachCustomerDetailPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.Contains, "/Customer/");
            return new CustomerDetailPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.IgnoreQueryEndsWith, "/Customer")]
        public static CustomerListPage AttachCustomerListPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.IgnoreQueryEndsWith, "/Customer");
            return new CustomerListPage(driver);
        }
    }
}
