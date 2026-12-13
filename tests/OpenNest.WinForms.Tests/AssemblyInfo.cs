// WinForms keeps process-wide state that is not safe to use from several UI threads: walking
// Application.OpenForms throws if another thread opens or closes a form, and the window ID table
// every TabControl writes to as its handle is created has no lock. Corrupting that table crashes
// the test host, so run one test at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
