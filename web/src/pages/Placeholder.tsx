import { TeacupDoodle } from "../components/doodles";
import { EmptyState } from "../components/pen";
import { useDocumentTitle } from "../app/use-document-title";

/** A page whose content comes in a later step: its heading and one handwritten line saying what will live here. */
export function Placeholder({
  title,
  heading,
  message,
}: {
  readonly title: string;
  readonly heading: string;
  readonly message: string;
}) {
  useDocumentTitle(title);
  return (
    <>
      <h1 className="m-0 font-serif text-3xl font-semibold">{heading}</h1>
      <EmptyState picture={<TeacupDoodle />} message={message} />
    </>
  );
}
