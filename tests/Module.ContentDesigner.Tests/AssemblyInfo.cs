// The studio's tests share process-wide state (the layout host registry, the icon set, the UI culture), so the tests
// all run in one collection, one after another: in parallel, a re-render caused by another test intermittently removed the handler of a button
// a test had just found (bUnit's UnknownEventHandlerIdException). Serial, the whole run takes about five seconds.
[assembly: Xunit.CollectionBehavior(Xunit.CollectionBehavior.CollectionPerAssembly)]
