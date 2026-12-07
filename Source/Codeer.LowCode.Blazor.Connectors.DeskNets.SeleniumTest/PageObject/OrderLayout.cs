using Codeer.LowCode.Blazor.SeleniumDrivers;
using OpenQA.Selenium;
using Selenium.StandardControls;
using Selenium.StandardControls.PageObjectUtility;
using Selenium.StandardControls.TestAssistant.GeneratorToolKit;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.PageObject
{
    //受注 (Example/Design/Modules/Order.mod.json)。明細は表部品 (OrderLine の列モードの一覧)、資料は添付ファイルのフィールド
    public class OrderDetailLayout : ComponentBase
    {
        public TextFieldDriver OrderNo => this.GetField("OrderNo").Wait();
        public TextFieldDriver Title => this.GetField("Title").Wait();
        public LinkFieldDriver<CustomerListLayout, CustomerSearchLayout> Customer => this.GetField("Customer").Wait();
        public TextFieldDriver CustomerNameRef => this.GetField("CustomerNameRef").Wait();
        public SelectFieldDriver Status => this.GetField("Status").Wait();
        public TextFieldDriver Total => this.GetField("Total").Wait();
        public ListFieldDriver<OrderLineListLayout> Lines => this.GetField("Lines").Wait();
        public SubmitButtonFieldDriver SubmitButton => this.GetField("SubmitButton").Wait();

        public OrderDetailLayout(IWebElement element) : base(element) { }

        public static implicit operator OrderDetailLayout(ElementFinder finder) => finder.Find<OrderDetailLayout>();
    }

    //明細の行 (列モードの一覧の行)
    public class OrderLineListLayout : ListLayoutBase
    {
        public SelectFieldDriver ProductCode => this.GetField("ProductCode").Wait();
        public TextFieldDriver ItemName => this.GetField("ItemName").Wait();
        public NumberFieldDriver Quantity => this.GetField("Quantity").Wait();
        public NumberFieldDriver UnitPrice => this.GetField("UnitPrice").Wait();
        public TextFieldDriver Amount => this.GetField("Amount").Wait();

        public OrderLineListLayout(IWebElement element) : base(element) { }

        public static implicit operator OrderLineListLayout(ElementFinder finder) => finder.Find<OrderLineListLayout>();
    }

    public class OrderListLayout : ListLayoutBase
    {
        public TextFieldDriver OrderNo => this.GetField("OrderNo").Wait();
        public TextFieldDriver Title => this.GetField("Title").Wait();
        public SelectFieldDriver Status => this.GetField("Status").Wait();
        /// <summary>リンク越しの項目 (顧客の顧客名) のセル。</summary>
        public IWebElement CustomerName => this.GetField("Customer.CustomerName").Wait().Find();
        /// <summary>資料 (一覧ではファイル名だけ)。</summary>
        public IWebElement Documents => this.GetField("Documents").Wait().Find();

        public OrderListLayout(IWebElement element) : base(element) { }

        public static implicit operator OrderListLayout(ElementFinder finder) => finder.Find<OrderListLayout>();
    }

    public class OrderSearchLayout : ComponentBase
    {
        public TextFieldSearchDriver OrderNo => this.GetField("OrderNo").Wait();
        public TextFieldSearchDriver CustomerName => this.GetField("Customer.CustomerName").Wait();

        public OrderSearchLayout(IWebElement element) : base(element) { }

        public static implicit operator OrderSearchLayout(ElementFinder finder) => finder.Find<OrderSearchLayout>();
    }

    public class OrderDetailPage : DetailPage<OrderDetailLayout>
    {
        public OrderDetailPage(IWebDriver driver) : base(driver) { }
    }

    public class OrderListPage : ListPage<OrderListLayout, OrderSearchLayout>
    {
        public OrderListPage(IWebDriver driver) : base(driver) { }
    }

    public static class OrderPageExtensions
    {
        [PageObjectIdentify(UrlCompareType.Contains, "/Order/")]
        public static OrderDetailPage AttachOrderDetailPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.Contains, "/Order/");
            return new OrderDetailPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.IgnoreQueryEndsWith, "/Order")]
        public static OrderListPage AttachOrderListPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.IgnoreQueryEndsWith, "/Order");
            return new OrderListPage(driver);
        }
    }
}
