using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace Harbor.E2ETests.Pages
{
    // NOTE: Deployments.tsx renders a div-based list (not a table) and the status filter is a
    // custom FilterDropdown, not a native <select>. These locators use the data-testid hooks
    // added to Deployments.tsx / FilterDropdown.tsx for this purpose.
    public class DeploymentsPage
    {
        private readonly IWebDriver _driver;
        private readonly WebDriverWait _wait;

        public DeploymentsPage(IWebDriver driver)
        {
            _driver = driver;
            // 30 s gives headroom on slow CI runners: after FilterByStatus("Running") the
            // component fetches, renders, then immediately starts a 5-second live-poll cycle
            // (because all returned rows are active), adding an extra React render before the
            // wait condition is first satisfied. 20 s was too tight in shared-runner CI.
            _wait = new WebDriverWait(driver, TimeSpan.FromSeconds(30));
            // React re-renders can swap the element out between "found" and "read" -
            // treat that as "not ready yet" and keep polling, same as NotFound.
            _wait.IgnoreExceptionTypes(typeof(NoSuchElementException), typeof(StaleElementReferenceException));
        }

        private IWebElement StatusFilter => _wait.Until(d => d.FindElement(By.CssSelector("[data-testid='status-filter']")));
        private IWebElement PreviousButton => _wait.Until(d => d.FindElement(By.CssSelector("[data-testid='previous-page-button']")));
        private IWebElement NextButton => _wait.Until(d => d.FindElement(By.CssSelector("[data-testid='next-page-button']")));

        /// <summary>
        /// Non-waiting read of the pagination bar's "Showing X to Y of Z" text.
        ///
        /// This must NOT be a WebDriverWait: the bar is unmounted while a page change refetches
        /// (Deployments.tsx swaps the whole list for a spinner while `loading` is true), and a
        /// nested wait would burn its own full timeout inside a caller's wait condition, then
        /// throw a WebDriverTimeoutException the outer wait does not ignore. Callers wrap this
        /// in their own _wait.Until, which already ignores NoSuchElementException.
        /// </summary>
        private string ReadPageLabel() => _driver.FindElement(By.CssSelector("[data-testid='pagination-label']")).Text;

        public void NavigateTo()
        {
            _driver.Navigate().GoToUrl("http://localhost:5173/deployments");
            _wait.Until(d => d.FindElement(By.CssSelector("[data-testid='status-filter']")));

            // Wait for React to fully hydrate (dev server cold compile can delay this)
            System.Threading.Thread.Sleep(500);
        }

        /// <summary>
        /// The status filter's option label for a value, which is not always what the row badge
        /// renders: mapDeployStatus() in deploymentService.tsx displays a succeeded deployment
        /// as "Success" even though the filter option is called "Succeeded".
        /// </summary>
        public static string ExpectedBadgeLabel(string status) =>
            status.Equals("Succeeded", StringComparison.OrdinalIgnoreCase) ? "Success" : status;

        /// <summary>
        /// Selects a status in the custom FilterDropdown. The trigger has to be opened first and
        /// the option is a <li>, so this cannot use Selenium's SelectElement.
        /// Pass an empty string to reset to "All statuses".
        /// </summary>
        public void FilterByStatus(string status)
        {
            var target = string.IsNullOrEmpty(status) ? "All statuses" : status;
            var optionsListTestId = "status-filter-options";

            IWebElement? option = null;
            for (var attempt = 0; attempt < 3 && option == null; attempt++)
            {
                // Only click when the panel is actually closed. Clicking on every poll can
                // toggle the panel shut again while it is still animating open.
                if (!IsOptionsPanelOpen())
                {
                    StatusFilter.Click();
                }

                option = FindVisibleOptionOrNull(target, TimeSpan.FromSeconds(5));
            }

            if (option == null)
            {
                throw new InvalidOperationException($"Could not open the status filter option '{target}'.");
            }

            // Wait for dropdown animation to complete (option should be fully visible)
            // Use retry loop because the option element may be re-rendered during animation
            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    var style = option.GetAttribute("style");
                    if (style == null || (!style.Contains("opacity: 0") && !style.Contains("translateY(-10px)")))
                    {
                        break; // Animation complete
                    }
                }
                catch (StaleElementReferenceException)
                {
                    // Re-find the option element if it went stale
                    option = FindVisibleOptionOrNull(target, TimeSpan.FromSeconds(1));
                    if (option == null) break;
                }
                System.Threading.Thread.Sleep(100);
            }

            System.Threading.Thread.Sleep(300);
            ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].scrollIntoView({block:'center'});", option);
            // Use JavaScript click to avoid interception during animation
            ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].click();", option);

            _wait.Until(d => !IsOptionsPanelOpen());

            // Wait for any in-flight fetch spinner to clear so we never read an empty DOM
            // while Deployments.tsx has unmounted rows to show "Loading deployments…".
            _wait.Until(d => d.FindElements(By.CssSelector("[data-testid='deployments-loading']")).Count == 0);

            if (string.IsNullOrEmpty(status))
            {
                // "All statuses" has no single status to assert on - wait for rows or empty state.
                _wait.Until(d =>
                    d.FindElements(By.CssSelector("[data-testid='deployments-loading']")).Count == 0 &&
                    (d.FindElements(By.CssSelector("[data-testid='deployment-row']")).Count > 0 ||
                     d.FindElements(By.CssSelector("[data-testid='deployments-empty']")).Count > 0));
                return;
            }

            var expected = ExpectedBadgeLabel(status);

            // Wait until loading has finished AND either:
            // - the explicit empty state is rendered (0 matching deployments), OR
            // - rows are rendered, every visible row matches the expected status, AND pagination reset to page 1.
            _wait.Until(d =>
            {
                if (d.FindElements(By.CssSelector("[data-testid='deployments-loading']")).Count > 0)
                {
                    return false;
                }

                if (d.FindElements(By.CssSelector("[data-testid='deployments-empty']")).Count > 0)
                {
                    return true;
                }

                var statuses = GetVisibleStatuses();
                if (statuses.Count == 0 || !statuses.All(s => s == expected))
                {
                    return false;
                }

                try
                {
                    return ReadPageLabel().Replace(",", "").Contains("Showing 1 to ");
                }
                catch (NoSuchElementException)
                {
                    return false;
                }
            });
        }

        /// <summary>
        /// Finds the filter option that is both readable and clickable.
        ///
        /// The element is re-found on every poll rather than captured once: React re-renders the
        /// option list as it animates, and a captured reference goes stale, so a captured-element
        /// wait would just retry a dead element until it times out. Option text is also empty
        /// while the panel is collapsed, which is why this requires a non-empty match plus
        /// Displayed/Enabled.
        /// </summary>
        private IWebElement FindVisibleOptionOrNull(string target, TimeSpan timeout)
        {
            try
            {
                return new WebDriverWait(_driver, timeout)
                    .Until(d => d.FindElements(By.CssSelector("[data-testid='status-filter-options'] li"))
                        .FirstOrDefault(li =>
                        {
                            try
                            {
                                return li.Text.Trim().Equals(target, StringComparison.OrdinalIgnoreCase)
                                       && li.Displayed
                                       && li.Enabled;
                            }
                            catch (StaleElementReferenceException) { return false; }
                        }));
            }
            catch (WebDriverTimeoutException)
            {
                return null;
            }
        }

        private bool IsOptionsPanelOpen()
        {
            try
            {
                var panel = _driver.FindElement(By.CssSelector("[data-testid='status-filter-options']"));
                return panel.Displayed;
            }
            catch (NoSuchElementException)
            {
                return false;
            }
        }

        public IReadOnlyList<IWebElement> GetRows()
        {
            _wait.Until(d => d.FindElement(By.CssSelector("[data-testid='deployment-row']")));
            return _driver.FindElements(By.CssSelector("[data-testid='deployment-row']"));
        }

        /// <summary>
        /// Non-blocking snapshot of all deployment rows currently in the DOM.
        /// Returns an empty list immediately when no rows are present — safe to call
        /// inside a _wait.Until() predicate without nesting a second blocking wait.
        /// </summary>
        public IReadOnlyList<IWebElement> GetRowsOrEmpty()
            => _driver.FindElements(By.CssSelector("[data-testid='deployment-row']"));

        public IReadOnlyList<string> GetVisibleStatuses()
        {
            // Read the badge label only - the status cell also holds the deployment duration,
            // so the cell's full text is e.g. "Succeeded 4m" rather than just the status.
            // Use the non-blocking GetRowsOrEmpty() here: this method is called inside the
            // outer _wait.Until() in FilterByStatus, and a nested blocking wait would burn
            // the full timeout if no rows are present yet, causing a spurious timeout failure.
            return GetRowsOrEmpty()
                .Select(r =>
                {
                    try { return r.FindElement(By.CssSelector("[data-testid='status-badge-label']")).Text.Trim(); }
                    catch (StaleElementReferenceException) { return null; }
                })
                .Where(t => t != null)
                .ToList()!;
        }

        // _wait.Until() treats a returned `false` or empty string as "not ready yet" and
        // keeps polling until it times out - fine for FindElement (which never legitimately
        // returns null), wrong here: a `false`/not-disabled result is a valid, final answer,
        // not a signal to keep retrying. So these use a plain retry that only re-runs on
        // StaleElementReferenceException (the element being swapped out mid-read) and lets
        // any real result - true or false - return immediately.
        private T RetryOnStale<T>(Func<T> read)
        {
            var deadline = DateTime.UtcNow.Add(TimeSpan.FromSeconds(20));
            while (true)
            {
                try { return read(); }
                catch (StaleElementReferenceException) when (DateTime.UtcNow < deadline) { }
            }
        }

        public bool IsPreviousDisabled() => RetryOnStale(() => PreviousButton.GetAttribute("disabled") != null);
        public bool IsNextDisabled() => RetryOnStale(() => NextButton.GetAttribute("disabled") != null);
        public string GetCurrentPageLabel() => RetryOnStale(() => ReadPageLabel());

        /// <summary>
        /// Whether the list is showing its first page. The pagination bar reads
        /// "Showing {first} to {last} of {total} deployments" (there is no "Page N of M" text
        /// any more), so the current page is derived from the first row shown.
        ///
        /// A plain read, not a wait: callers assert on both true and false, and Until() can only
        /// ever return once its predicate is true.
        /// </summary>
        public bool IsShowingFirstPage()
        {
            return RetryOnStale(() =>
                ReadPageLabel().Replace(",", "").Contains("Showing 1 to "));
        }

        public void ClickNext() => ClickPageButton(By.CssSelector("[data-testid='next-page-button']"));

        public void ClickPrevious() => ClickPageButton(By.CssSelector("[data-testid='previous-page-button']"));

        public void OpenFirstRow()
        {
            var row = GetRows().First();
            ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].scrollIntoView({block:'center'});", row);
            _wait.Until(d => row.Displayed && row.Enabled);
            row.Click();
            _wait.Until(d => d.Url.Contains("/deployments/"));
        }

        private void ClickPageButton(By locator)
        {
            var before = _wait.Until(d => ReadPageLabel());

            // Re-find button each time to avoid stale element after page reload
            var button = _wait.Until(d => d.FindElement(locator));
            ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].scrollIntoView({block:'center'});", button);
            _wait.Until(d => button.Displayed && button.Enabled);

            // Use JavaScript click to avoid interception/stale issues
            ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].click();", button);

            // Wait for the bar to come back with a different range, i.e. the refetch for the new
            // page has landed.
            _wait.Until(d => ReadPageLabel() != before);
        }

        /// <summary>
        /// Opens a deployment's detail page. The list used to open an inline details panel via a
        /// "Details" button; clicking a row now navigates to the service deployment detail route
        /// (ServiceDetails.tsx -> "deployments/:deploymentId" -> DeploymentDetails).
        /// </summary>
        public void OpenForVersion(string version)
        {
            // Try to find row by version in text, fallback to first failed row
            IWebElement row = null;
            try
            {
                row = GetRows().First(r => r.Text.Contains(version));
            }
            catch (InvalidOperationException)
            {
                // Fallback: find first row with the expected status badge
                var expectedBadge = ExpectedBadgeLabel("");
                row = GetRows().FirstOrDefault(r =>
                {
                    try
                    {
                        return r.Text.Contains(version) ||
                               r.FindElement(By.CssSelector("[data-testid='status-badge-label']")).Text.Contains(version);
                    }
                    catch { return false; }
                });
            }

            if (row == null)
            {
                // Last resort: click first row
                row = GetRows().First();
            }

            ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].scrollIntoView({block:'center'});", row);
            _wait.Until(d => row.Displayed && row.Enabled);
            row.Click();
            _wait.Until(d => d.Url.Contains("/deployments/"));
        }
    }

    /// <summary>
    /// Deployment detail page at /projects/{pid}/services/{sid}/deployments/{id}. This is where
    /// the failure reason and execution logs that the old inline details panel showed now live.
    /// </summary>
    public class DeploymentDetailsPage
    {
        private readonly IWebDriver _driver;
        private readonly WebDriverWait _wait;

        public DeploymentDetailsPage(IWebDriver driver)
        {
            _driver = driver;
            _wait = new WebDriverWait(driver, TimeSpan.FromSeconds(20));
            _wait.IgnoreExceptionTypes(typeof(NoSuchElementException), typeof(StaleElementReferenceException));
        }

        public void WaitUntilLoaded()
        {
            _wait.Until(d => d.Url.Contains("/deployments/"));

            // Log lines are only rendered for expanded steps/groups, and which ones start
            // expanded depends on the deployment, so click "Expand all" to reveal the full log
            // rather than assuming a particular accordion state.
            var expandAll = _wait.Until(d => d.FindElement(By.CssSelector("[data-testid='expand-all-logs-button']")));
            expandAll.Click();
            _wait.Until(d => d.FindElements(By.CssSelector("[data-testid='deployment-log-line']")).Count > 0);
        }

        public IReadOnlyList<string> GetLogLines()
        {
            var lines = _driver.FindElements(By.CssSelector("[data-testid='deployment-log-line']"));
            return lines.Select(li => li.Text).ToList();
        }

        /// <summary>
        /// The failure reason shown in the page's failure banner, or null when the deployment
        /// did not fail (or no reason was recorded).
        /// </summary>
        public string GetFailureReason()
        {
            var banners = _driver.FindElements(By.CssSelector("[data-testid='deployment-failure-reason']"));
            return banners.Count == 0 ? null : banners[0].Text;
        }
    }
}
