/**
 * A request value that cannot be used. `field` is the path of the value in the request, and
 * `status` is the HTTP status the request is answered with.
 */
export class ValidationError extends Error {
  readonly status = 400;
  readonly field: string;

  /**
   * @param field Path of the value in the request, for example 'options.plugins.datalabels.formatter'.
   * @param message What the value must be.
   */
  constructor(field: string, message: string) {
    super(`${field}: ${message}`);
    this.name = 'ValidationError';
    this.field = field;
  }
}

/** The part of the data label context a formatter reads. */
export type FormatterContext = {
  chart?: { data?: { datasets?: ({ data?: unknown } | null)[] } };
};

/** Returns the label of one value. An empty string draws no label. */
export type DataLabelFormatter = (value: any, context: FormatterContext) => unknown;

/** A whole number a formatter takes. */
type FormatterParameter = { name: string; default: number; min: number; max?: number };

type FormatterDefinition = {
  parameters: FormatterParameter[];
  create: (parameters: Record<string, number>) => DataLabelFormatter;
};

/** The path of the data label formatter in a request. */
export const formatterField = 'options.plugins.datalabels.formatter';

/**
 * The formatters a chart can name. Each labels a value with the arithmetic JavaScript applies to
 * the values JSON carries, so a null counts as zero in a sum and in a comparison.
 */
const definitions = new Map<string, FormatterDefinition>([
  [
    // The value as a percentage of the sum of one dataset: 30 of 80 is '37.50%'.
    // A sum of zero gives 'NaN%' for a value of zero and 'Infinity%' or '-Infinity%' for any other.
    // A dataset that does not exist has a sum of zero.
    'percentOfDatasetTotal',
    {
      parameters: [
        { name: 'datasetIndex', default: 0, min: 0 },
        { name: 'decimals', default: 2, min: 0, max: 6 },
      ],
      create:
        ({ datasetIndex, decimals }) =>
        (value, context) => {
          const datapoints = context?.chart?.data?.datasets?.[datasetIndex]?.data;
          const total = (Array.isArray(datapoints) ? datapoints : []).reduce(
            (sum, datapoint) => sum + datapoint,
            0,
          );
          const percentage = (value / total) * 100;
          return percentage.toFixed(decimals) + '%';
        },
    },
  ],
  [
    // The value when it is above zero, otherwise no label.
    'hideNonPositive',
    { parameters: [], create: () => (value) => (value > 0 ? value : '') },
  ],
  [
    // The value followed by a percent sign: 30 is '30%'.
    'percentSuffix',
    { parameters: [], create: () => (value) => value + '%' },
  ],
  [
    // The value as it is.
    'identity',
    { parameters: [], create: () => (value) => value },
  ],
]);

/** The names a formatter object can use. */
export const formatterNames = [...definitions.keys()];

/**
 * Collapse each run of whitespace outside quoted text to one space and remove it from both ends.
 * Text inside single quotes, double quotes or backticks is kept as it is.
 * @param text The text to normalise.
 * @returns The normalised text.
 */
export const collapseWhitespace = (text: string) => {
  let result = '';
  let quote: string | undefined;
  let pendingSpace = false;
  for (let i = 0; i < text.length; i++) {
    const char = text[i];
    if (quote !== undefined) {
      result += char;
      if (char === '\\' && i + 1 < text.length) result += text[++i];
      else if (char === quote) quote = undefined;
      continue;
    }
    if (/\s/.test(char)) {
      pendingSpace = result.length > 0;
      continue;
    }
    if (pendingSpace) {
      result += ' ';
      pendingSpace = false;
    }
    if (char === "'" || char === '"' || char === '`') quote = char;
    result += char;
  }
  return result;
};

/**
 * The formatter texts that chart templates and report sections hold, and the registry entry each
 * one stands for. A text is compared after `collapseWhitespace`.
 */
const knownFormatterTexts = new Map<string, string>(
  [
    [
      "(value, ctx) => { const datapoints = ctx.chart.data.datasets[0].data; const total = datapoints.reduce((total, datapoint) => total + datapoint, 0); const percentage = value / total * 100; return percentage.toFixed(2) + '%'; }",
      'percentOfDatasetTotal',
    ],
    ["(value) => { return value > 0 ? value : ''; }", 'hideNonPositive'],
    ["(value) => value + '%'", 'percentSuffix'],
    ['(value) => value', 'identity'],
  ].map(([text, name]) => [collapseWhitespace(text), name]),
);

/**
 * Create the named formatter with the parameters provided.
 * @param name The name in the registry.
 * @param values The parameter values; one that is not provided takes its default.
 * @param field Path of the formatter in the request.
 * @returns The formatter.
 */
const createFormatter = (name: unknown, values: Record<string, unknown>, field: string) => {
  const definition = typeof name === 'string' ? definitions.get(name) : undefined;
  if (definition === undefined) {
    throw new ValidationError(`${field}.name`, `must be one of: ${formatterNames.join(', ')}`);
  }

  const parameters: Record<string, number> = {};
  for (const parameter of definition.parameters) {
    const value = values[parameter.name];
    if (value === undefined) {
      parameters[parameter.name] = parameter.default;
      continue;
    }
    const max = parameter.max ?? Number.MAX_SAFE_INTEGER;
    if (
      !Number.isSafeInteger(value) ||
      (value as number) < parameter.min ||
      (value as number) > max
    ) {
      throw new ValidationError(
        `${field}.${parameter.name}`,
        parameter.max === undefined
          ? `must be a whole number of ${parameter.min} or more`
          : `must be a whole number from ${parameter.min} to ${parameter.max}`,
      );
    }
    parameters[parameter.name] = value as number;
  }

  const names = definition.parameters.map((parameter) => parameter.name);
  if (Object.keys(values).some((key) => !names.includes(key))) {
    throw new ValidationError(
      field,
      names.length
        ? `the ${name} formatter takes only these parameters: ${names.join(', ')}`
        : `the ${name} formatter takes no parameters`,
    );
  }

  return definition.create(parameters);
};

/**
 * Resolve the data label formatter of a chart. The value is either an object with the `name` of a
 * formatter and its parameters, for example `{ "name": "percentOfDatasetTotal", "decimals": 1 }`,
 * or one of the known formatter texts. Nothing in the value is run: it selects a function of this
 * module.
 * @param value The formatter value from the chart options.
 * @param field Path of the value in the request, used in the validation message.
 * @returns The formatter, or undefined when there is no value or the text is blank.
 * @throws ValidationError when the value is not a formatter this service has.
 */
export const resolveFormatter = (
  value: unknown,
  field: string = formatterField,
): DataLabelFormatter | undefined => {
  if (value === undefined || value === null) return undefined;

  if (typeof value === 'string') {
    const text = collapseWhitespace(value);
    if (text === '') return undefined;
    const name = knownFormatterTexts.get(text);
    if (name === undefined) {
      throw new ValidationError(
        field,
        `the text is not a formatter this service has; use an object with a "name" of ${formatterNames.join(', ')}`,
      );
    }
    return createFormatter(name, {}, field);
  }

  if (typeof value === 'object' && !Array.isArray(value)) {
    const { name, ...parameters } = value as Record<string, unknown>;
    return createFormatter(name, parameters, field);
  }

  throw new ValidationError(field, 'must be an object with a "name", or a known formatter text');
};
