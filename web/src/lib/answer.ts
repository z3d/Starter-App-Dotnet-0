// The answer to what is on the screen now. A check or a quote belongs to exactly what was asked: once a box it read has changed,
// showing it, or saving by it, would act on something the person has already corrected.
export function answerFor<TAnswer, TAsked>(
  mutation: { data: TAnswer | undefined; variables: TAsked | undefined },
  onScreen: NoInfer<TAsked>,
): TAnswer | undefined {
  return JSON.stringify(mutation.variables) === JSON.stringify(onScreen) ? mutation.data : undefined
}
