import { ValidationError, resolveFormatter } from './formatters';

/** The path of the plugin options in a request. */
const pluginsField = 'options.plugins';

/** The path of the data label options in a request. */
const dataLabelsField = `${pluginsField}.datalabels`;

const isObject = (value: unknown) =>
  value !== null && typeof value === 'object' && !Array.isArray(value);

/**
 * Apply the defaults of this service to the Chart.js options and resolve the data label formatter.
 * Data label options of `false` mean no data labels: they are kept as they are, without defaults
 * or a formatter.
 * @param values The Chart.js options.
 * @returns The options.
 * @throws ValidationError when the plugin options are not an object, when the data label options
 * are neither an object nor `false`, or when the formatter is not one this service has.
 */
export const applyChartJsOptions = (values: any) => {
  const options = { ...values };

  // Ensure default configuration properties exist.
  if (options.plugins === undefined) {
    options.plugins = {};
  }
  if (!isObject(options.plugins)) {
    throw new ValidationError(pluginsField, 'must be an object');
  }

  const dataLabels = options.plugins.datalabels !== false;
  if (dataLabels) {
    if (options.plugins.datalabels === undefined) {
      options.plugins.datalabels = {};
    }
    if (!isObject(options.plugins.datalabels)) {
      throw new ValidationError(dataLabelsField, 'must be an object, or false for no data labels');
    }
    if (options.plugins.datalabels.labels === undefined) {
      options.plugins.datalabels.labels = {};
    }
    if (options.plugins.datalabels.labels.title === undefined) {
      options.plugins.datalabels.labels.title = {};
    }
  }

  if (options.plugins.legend === undefined) {
    options.plugins.legend = {};
  }
  if (options.plugins.legend.labels === undefined) {
    options.plugins.legend.labels = {};
  }
  if (options.plugins.legend.title === undefined) {
    options.plugins.legend.title = {};
  }
  if (options.plugins.title === undefined) {
    options.plugins.title = {};
  }
  if (options.plugins.subtitle === undefined) {
    options.plugins.subtitle = {};
  }

  if (dataLabels && options.plugins.datalabels.labels.title.display === undefined) {
    // Default this property.
    options.plugins.datalabels.labels.title.display = false;
  }
  if (options.plugins.legend.title.display === undefined) {
    // Default this property.
    options.plugins.legend.title.display = false;
  }
  if (options.plugins.title.display === undefined) {
    // Default this property.
    options.plugins.title.display = false;
  }
  if (options.plugins.subtitle.display === undefined) {
    // Default this property.
    options.plugins.subtitle.display = false;
  }

  if (dataLabels && options.plugins.datalabels.formatter) {
    // The formatter names a function of this service; a formatter that is not set is left alone.
    options.plugins.datalabels.formatter = resolveFormatter(options.plugins.datalabels.formatter);
  }

  return options;
};
