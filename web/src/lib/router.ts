// A page is drawn afresh when its address names another record. The router keeps it otherwise, and what was filled in for the first stays in
// the boxes and is saved on the second: one house's price was put on another.
export const drawnAfreshForEachRecord = {
  defaultRemountDeps: ({ params }: { params: unknown }) => params,
}
