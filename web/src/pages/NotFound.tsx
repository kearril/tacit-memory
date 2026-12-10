import { Link } from "react-router";
import { TeacupDoodle } from "../components/doodles";
import { EmptyState } from "../components/pen";
import { useDocumentTitle } from "../app/use-document-title";
import { copy } from "../copy";
import { paths } from "../lib/routes";

export function NotFound() {
  useDocumentTitle(copy.notFound.title);
  return (
    <>
      <h1 className="m-0 font-serif text-3xl font-semibold">{copy.notFound.heading}</h1>
      <EmptyState
        picture={<TeacupDoodle />}
        message={copy.notFound.body}
        action={
          <Link to={paths.today} className="text-forest underline decoration-forest-mist underline-offset-4">
            {copy.notFound.back}
          </Link>
        }
      />
    </>
  );
}
