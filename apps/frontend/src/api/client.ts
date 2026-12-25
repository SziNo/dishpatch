import createClient, { type Middleware } from "openapi-fetch";
import type { paths } from "./schema";

/** An answer of the API that is not a success, or no answer at all (status 0). */
export class Problem extends Error {
  constructor(
    readonly status: number,
    /** The API's name for it, like "cart_empty". */
    readonly code?: string,
    /** The messages of a wrong form, by field. */
    readonly fields: Record<string, string[]> = {},
    readonly orderId?: string,
  ) {
    super(`problem ${status} ${code ?? ""}`.trim());
  }
}

let token: () => string | undefined = () => undefined;
let refused: () => void = () => undefined;

/** The sign-in gives its token here; it is also told when the API does not take it any more. */
export function useToken(
  read: () => string | undefined,
  onRefused: () => void,
) {
  token = read;
  refused = onRefused;
}

const signIn: Middleware = {
  onRequest({ request }) {
    const value = token();
    if (value) {
      request.headers.set("Authorization", `Bearer ${value}`);
    }
    return request;
  },
};

export const api = createClient<paths>({
  baseUrl: window.location.origin,
  // Longer than the API's own limit for a payment (7 seconds), so its answer comes first.
  fetch: (request) => fetch(request, { signal: AbortSignal.timeout(20_000) }),
});
api.use(signIn);

/** The API names a wrong field like its own class does: "DeliveryAddress". */
const camelCase = (errors: Record<string, string[]>) =>
  Object.fromEntries(
    Object.entries(errors).map(([name, messages]) => [
      name.charAt(0).toLowerCase() + name.slice(1),
      messages,
    ]),
  );

/** The data of an answer; everything else is thrown as a Problem. */
export async function call<T>(
  answer: Promise<{ data?: T; error?: unknown; response: Response }>,
): Promise<T> {
  let result;
  try {
    result = await answer;
  } catch {
    throw new Problem(0);
  }
  if (result.response.ok) {
    return result.data as T;
  }
  if (result.response.status === 401) {
    refused();
  }
  const problem = (
    typeof result.error === "object" && result.error !== null
      ? result.error
      : {}
  ) as {
    code?: string;
    errors?: Record<string, string[]>;
    orderId?: string;
  };
  throw new Problem(
    result.response.status,
    problem.code,
    camelCase(problem.errors ?? {}),
    problem.orderId,
  );
}
