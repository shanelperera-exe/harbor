using System;
using System.Linq;
using Harbor.E2ETests.Pages;
using NUnit.Framework;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace Harbor.E2ETests.Tests
{
    // Covers primary navigation & remaining authenticated/unauthenticated user flows:
    // Home landing page (/), unauthenticated redirect to /login, Deployment Dashboard (/dashboard),
    // Global Environments index (/environments), and Account Settings (/settings).
    [TestFixture]
    public class DashboardAndNavigationTests : BaseTest
    {
        private const string SeededUsername = "qa_tester2";
        private const string SeededPassword = "Test@1234";

        private WebDriverWait CreateWait(int seconds = 20)
        {
            var wait = new WebDriverWait(Driver, TimeSpan.FromSeconds(seconds));
            wait.IgnoreExceptionTypes(typeof(NoSuchElementException), typeof(StaleElementReferenceException));
            return wait;
        }

        private void LoginAsSeededUser()
        {
            var loginPage = new LoginPage(Driver);
            loginPage.NavigateTo();
            loginPage.Login(SeededUsername, SeededPassword);

            CreateWait().Until(d => d.Url.Contains("/projects") || d.Url.Contains("/dashboard"));
        }

        private string LoginAsFreshUser()
        {
            var uniqueId = Guid.NewGuid().ToString("N").Substring(0, 8);
            var username = $"user_{uniqueId}";
            var email = $"user_{uniqueId}@example.com";

            var createAccountPage = new CreateAccountPage(Driver);
            createAccountPage.NavigateTo();
            createAccountPage.CreateAccount(username, email, "ValidPassword123!");

            CreateWait().Until(d => d.Url.Contains("/projects"));
            return username;
        }

        [Test]
        public void HomePage_WhenUnauthenticated_RendersLandingPageAndGetStartedCta()
        {
            Driver.Navigate().GoToUrl("http://localhost:5173/");

            var wait = CreateWait();
            var heading = wait.Until(d => d.FindElement(By.TagName("h1")));
            var ctaLink = wait.Until(d => d.FindElement(By.CssSelector("a[href='/register']")));

            Assert.Multiple(() =>
            {
                Assert.That(heading.Displayed, Is.True);
                Assert.That(heading.Text, Does.Contain("deployment"));
                Assert.That(ctaLink.Displayed, Is.True);
            });
        }

        [Test]
        public void ProtectedRoute_WhenUnauthenticated_RedirectsToLogin()
        {
            Driver.Navigate().GoToUrl("http://localhost:5173/dashboard");

            var wait = CreateWait();
            wait.Until(d => d.Url.Contains("/login"));

            Assert.That(Driver.Url, Does.Contain("/login"));
        }

        [Test]
        public void Dashboard_AsSeededUser_DisplaysMetricsProjectsAndRecentDeployments()
        {
            LoginAsSeededUser();

            Driver.Navigate().GoToUrl("http://localhost:5173/dashboard");
            var wait = CreateWait(25);

            var container = wait.Until(d => d.FindElement(By.Id("dashboard-container")));
            var totalProjectsCard = wait.Until(d => d.FindElement(By.Id("metric-total-projects")));
            var totalDeploymentsCard = wait.Until(d => d.FindElement(By.Id("metric-total-deployments")));
            var deploymentItems = wait.Until(d =>
            {
                var items = d.FindElements(By.CssSelector("[data-testid^='deployment-item-']"));
                return items.Count > 0 ? items : null;
            });

            Assert.Multiple(() =>
            {
                Assert.That(container.Displayed, Is.True);
                Assert.That(totalProjectsCard.Text, Does.Contain("Projects").IgnoreCase);
                Assert.That(totalDeploymentsCard.Text, Does.Contain("Deployments").IgnoreCase);
                Assert.That(deploymentItems.Count, Is.GreaterThan(0));
            });
        }

        [Test]
        public void Dashboard_AsFreshUserWithNoProjects_DisplaysOnboardingEmptyState()
        {
            LoginAsFreshUser();

            Driver.Navigate().GoToUrl("http://localhost:5173/dashboard");
            var wait = CreateWait();

            var emptyState = wait.Until(d => d.FindElement(By.Id("dashboard-empty")));
            var newProjectButton = wait.Until(d => d.FindElement(By.CssSelector("[data-testid='btn-new-project-empty']")));

            Assert.Multiple(() =>
            {
                Assert.That(emptyState.Displayed, Is.True);
                Assert.That(emptyState.Text, Does.Contain("Welcome to Harbor"));
                Assert.That(newProjectButton.Displayed, Is.True);
            });
        }

        [Test]
        public void EnvironmentsIndex_AsSeededUser_ListsProjectsAndNavigatesToProjectEnvironments()
        {
            LoginAsSeededUser();

            Driver.Navigate().GoToUrl("http://localhost:5173/environments");
            var wait = CreateWait();

            var projectLink = wait.Until(d =>
                d.FindElements(By.CssSelector("a[href*='/environments']"))
                    .FirstOrDefault(a => a.Displayed && a.Text.Contains("qa_seeded_project")));

            Assert.That(projectLink, Is.Not.Null, "Expected seeded project link on /environments page.");

            ((IJavaScriptExecutor)Driver).ExecuteScript("arguments[0].click();", projectLink!);
            wait.Until(d => d.Url.Contains("/projects/") && d.Url.Contains("/environments"));

            Assert.That(Driver.Url, Does.Contain("/environments"));
        }

        [Test]
        public void AccountSettings_AsFreshUser_LoadsProfileAndUpdatesUsername()
        {
            var initialUsername = LoginAsFreshUser();

            Driver.Navigate().GoToUrl("http://localhost:5173/settings");
            var wait = CreateWait();

            var nameInput = wait.Until(d =>
            {
                var input = d.FindElement(By.Id("name"));
                return input.GetAttribute("value") == initialUsername ? input : null;
            });
            Assert.That(nameInput.GetAttribute("value"), Is.EqualTo(initialUsername));

            var profileForm = nameInput.FindElement(By.XPath("./ancestor::form"));
            var editButton = profileForm.FindElement(By.XPath(".//button[contains(., 'Edit')]"));
            ((IJavaScriptExecutor)Driver).ExecuteScript("arguments[0].click();", editButton);

            wait.Until(d => d.FindElement(By.Id("name")).GetAttribute("readonly") == null);

            var updatedUsername = $"{initialUsername}_ed";
            var editableInput = Driver.FindElement(By.Id("name"));
            editableInput.Clear();
            editableInput.SendKeys(updatedUsername);

            var saveButton = Driver.FindElement(By.Id("name"))
                .FindElement(By.XPath("./ancestor::form//button[@type='submit']"));
            wait.Until(_ => saveButton.Enabled);
            ((IJavaScriptExecutor)Driver).ExecuteScript("arguments[0].click();", saveButton);

            // Wait for edit mode to close (Edit button returns) and verify persistence after reload
            wait.Until(d =>
                d.FindElement(By.Id("name"))
                    .FindElements(By.XPath("./ancestor::form//button[contains(., 'Edit')]")).Count > 0);

            Driver.Navigate().Refresh();
            var persisted = wait.Until(d =>
            {
                var input = d.FindElement(By.Id("name"));
                return input.GetAttribute("value") == updatedUsername ? input : null;
            });

            Assert.That(persisted.GetAttribute("value"), Is.EqualTo(updatedUsername));
        }
    }
}
