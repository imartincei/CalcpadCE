using System;
using K = Calcpad.Core.CalcpadErrorKind;
using System.Xml.Linq;
namespace Calcpad.Core
{
    internal static class Exceptions
    {
        internal enum Items
        {
            Index,
            Count,
            NumRows,
            NumCols,
            Argument,
            Result,
            Variable,
            IndexTarget,
            Limit,
            Value,
        }

        private static string ItemToString(Items item) =>
            item switch
            {
                Items.Index => Messages.Index,
                Items.Count => Messages.Count,
                Items.NumRows => Messages.Number_of_rows,
                Items.NumCols => Messages.Number_of_columns,
                Items.Argument => Messages.Argument,
                Items.Result => Messages.Result,
                Items.Variable => Messages.Variable,
                Items.IndexTarget => Messages.Index_target,
                Items.Limit => Messages.Limit,
                Items.Value => Messages.Value,
                _ => throw new ArgumentException(Messages.Invalid_item),
            };

        internal static MathParserException IncompleteExpression() =>
            new(Messages.Incomplete_expression, "CPD-3407", K.Syntax);

        internal static MathParserException MissingLeftBracket() =>
            new(Messages.Missing_left_bracket, "CPD-3102", K.Syntax);

        internal static MathParserException MissingRightBracket() =>
            new(Messages.Missing_right_bracket, "CPD-3101", K.Syntax);

        internal static MathParserException InvalidSymbol(char c) =>
            new(string.Format(Messages.Invalid_symbol_0, c), "CPD-3401", K.Syntax);

        internal static MathParserException InvalidUnits(string s) =>
            new(string.Format(Messages.Invalid_units_0, s), "CPD-3310", K.Names);

        internal static MathParserException InvalidLiteral(string s, string literal) =>
            new(string.Format(Messages.Cannot_evaluate_0_as_1, s, literal), "CPD-5101", K.Syntax);

        internal static MathParserException InvalidNumber(string s) =>
            InvalidLiteral(s, "number");

        internal static MathParserException InvalidOperator(char c) =>
            new(string.Format(Messages.Invalid_operator_0, c), "CPD-3401", K.Syntax);

        internal static MathParserException PowerNotUnitless() =>
            new(Messages.Power_must_be_unitless, "CPD-5401", K.Values);

        internal static MathParserException ResultIsNotUnits() =>
            new(Messages.The_expression_on_the_right_does_not_evaluate_to_units, "CPD-5402", K.Values);

        internal static MathParserException CannotEvaluateFunction(string s) =>
            new(string.Format(Messages.Cannot_evaluate_the_function_f_for_v_equals_0, s), "CPD-5601", K.Values);

        internal static MathParserException FunctionNotDefined(string s) =>
            new(string.Format(Messages.The_function_f_is_not_defined_for_v_equals_0, s), "CPD-5602", K.Values);

        internal static MathParserException InconsistentUnits(string u1, string u2) =>
            new(string.Format(Messages.Inconsistent_units_0_and_1, u1, u2), "CPD-5403", K.Values);

        internal static MathParserException IterationLimits(string l1, string l2) =>
            new(string.Format(Messages.Limits_out_of_range_0_1, l1, l2), "CPD-5603", K.Values);

        internal static MathParserException InvalidUnitsFunction(string function, string unit) =>
            new(string.Format(Messages.Invalid_units_for_function_0_1, function, unit), "CPD-5404", K.Values);

        internal static MathParserException RootUnitless() =>
            new(Messages.Root_index_must_be_unitless, "CPD-5405", K.Values);

        internal static MathParserException RootComplex() =>
            new(Messages.Root_index_cannot_be_a_complex_number, "CPD-5406", K.Values);

        internal static MathParserException RootInteger() =>
            new(Messages.Root_index_must_be_integer_more_than_1, "CPD-5407", K.Values);

        internal static MathParserException FactorialArgumentOutOfRange() =>
            new(Messages.Argument_out_of_range_for_n_factorial, "CPD-5408", K.Values);

        internal static MathParserException FactorialArgumentUnitless() =>
            new(Messages.The_argument_of_n_factorial_must_be_unitless, "CPD-5409", K.Values);

        internal static MathParserException FactorialArgumentPositiveInteger() =>
            new(Messages.The_argument_of_n_factorial_must_be_a_positive_integer, "CPD-5410", K.Values);

        internal static MathParserException FactorialArgumentComplex() =>
            new(Messages.The_argument_of_n_factorial_cannot_be_complex, "CPD-5411", K.Values);

        internal static MathParserException RemainderUnits(string u1, string u2) =>
            new(string.Format(Messages.Cannot_evaluate_remainder_0_1_Denominator_must_be_unitless, u1, u2), "CPD-5412", K.Values);

        internal static MathParserException BothValuesInteger() =>
            new(Messages.Both_values_must_be_integers, "CPD-5413", K.Values);

        internal static MathParserException VariableNotExist(string name) =>
            new(string.Format(Messages.Variable_0_does_not_exist, name), "CPD-3410", K.Names) { Name = name };

        internal static MathParserException UnitNotExist(string name) =>
            new(string.Format(Messages.Unit_0_does_not_exist, name), "CPD-3310", K.Names);

        internal static MathParserException InteruptedByUser() =>
            new(Messages.Interrupted_by_user, "CPD-5901", K.Values);

        internal static MathParserException CalculationsNotActive() =>
            new(Messages.Calculations_not_active, "CPD-5902", K.Values);

        internal static MathParserException ExpressionEmpty() =>
            new(Messages.Expression_is_empty, "CPD-5102", K.Syntax);

        internal static MathParserException MissingOperand() =>
            new(Messages.Missing_operand, "CPD-5103", K.Syntax);

        internal static MathParserException InvalidFunction(string s) =>
            new(string.Format(Messages.Invalid_function_0, s), "CPD-3305", K.Names) { Name = s };

        internal static MathParserException InvalidVariableName(string s) =>
            new(string.Format(Messages.Invalid_variable_name_0, s), "CPD-3201", K.Syntax);

        internal static MathParserException CannotEvaluateAsType(string literal, string type) =>
            new(string.Format(Messages.Cannot_evaluate_0_as_1, literal, type), "CPD-5104", K.Syntax);

        internal static MathParserException StackLeak() =>
            new(Messages.Stack_memory_leak_Invalid_expression, "CPD-5105", K.Syntax);

        internal static MathParserException StackEmpty() =>
            new(Messages.Stack_empty_Invalid_expression, "CPD-5106", K.Syntax);

        internal static MathParserException UndefinedInputField() =>
            new(Messages.Undefined_input_field, "CPD-5107", K.Syntax);

        internal static MathParserException UndefinedVariableOrUnits(string s) =>
            new(string.Format(Messages.Undefined_variable_or_units_0, s), "CPD-3301", K.Names) { Name = s };

        internal static MathParserException ErrorEvaluatingAsFunction(string s) =>
            new(string.Format(Messages.Error_evaluating_0_as_function, s), "CPD-5301", K.Names);

        internal static MathParserException ErrorEvaluatingAsFunctionOrOperator(string s) =>
            new(string.Format(Messages.Error_evaluating_0_as_function_or_operator, s), "CPD-5302", K.Names);

        internal static MathParserException CannotRewriteUnits(string s) =>
            new(string.Format(Messages.Cannot_rewrite_existing_units_0, s), "CPD-5303", K.Names);

        internal static MathParserException InconsistentTargetUnits(string sourceUnits, string targetUnits) =>
            new(string.Format(Messages.The_calculated_units_0_are_inconsistent_with_the_target_units_1, sourceUnits, targetUnits), "CPD-5414", K.Values);

        internal static MathParserException InvalidCharacter(char c) =>
            new(string.Format(Messages.Invalid_character_exception, c), "CPD-3201", K.Syntax);

        internal static MathParserException ImproperAssignment() =>
            new(Messages.Improper_use_of_the_assignment_operator_equals, "CPD-3404", K.Syntax);

        internal static MathParserException MissingLeftSolverBracket() =>
            new(Messages.Missing_left_bracket_in_solver_command, "CPD-3106", K.Syntax);

        internal static MathParserException MissingRightSolverBracket() =>
            new(Messages.Missing_right_bracket_in_solver_command, "CPD-3105", K.Syntax);

        internal static MathParserException InvalidMacro(string s) =>
            new(string.Format(Messages.Invalid_macro_identifier_0, s), "CPD-3303", K.Names);

        internal static MathParserException InvalidSolver(string s) =>
            new(string.Format(Messages.Invalid_solver_command_definition_0, s), "CPD-3402", K.Syntax);

        internal static MathParserException ErrorParsingUnits(string s) =>
            new(string.Format(Messages.Error_parsing_0_as_units, s), "CPD-3310", K.Names);

        internal static MathParserException ErrorParsingNumber(string s) =>
            new(string.Format(Messages.Error_parsing_0_as_number, s), "CPD-5108", K.Syntax);

        internal static MathParserException MissingDelimiter(char delimiter, string script) =>
            new(string.Format(Messages.Missing_delimiter_0_in_solver_command_1, delimiter, script), "CPD-3406", K.Syntax);

        internal static MathParserException MultipleAssignments(string s) =>
            new(string.Format(Messages.More_than_one_operator_equals_in_0, s), "CPD-5109", K.Syntax);

        internal static MathParserException NotConstantExpression(string s) =>
            new(string.Format(Messages.The_expression_on_the_right_side_must_be_constant_0, s), "CPD-5304", K.Names);

        internal static MathParserException InconsistentUnits1(string variable, string units) =>
            new(string.Format(Messages.Inconsistent_units_for_0_equals_1, variable, units), "CPD-5415", K.Values);

        internal static MathParserException InconsistentUnits2(string variable, string u1, string u2) =>
            new(string.Format(Messages.Inconsistent_units_for_0_equals_1_2, variable, u1, u2), "CPD-5416", K.Values);

        internal static MathParserException NoSolution(string s) =>
            new(string.Format(Messages.No_solution_for_0, s), "CPD-5604", K.Values);

        internal static MathParserException RecursionNotAllowed(string s) =>
            new(string.Format(Messages.Recursion_is_not_allowed_in_function_definition_0, s), "CPD-5305", K.Names);

        internal static MathParserException AssignmentPreceded() =>
            new(Messages.The_assignment_equals_must_be_preceded_by_custom_function_or_variable, "CPD-5122", K.Syntax);

        internal static MathParserException AssignmentNotFirst() =>
            new(Messages.Assignment_equals_must_be_the_first_operator_in_the_expression, "CPD-3404", K.Syntax);

        internal static MathParserException InvalidSyntax(string s) =>
           new(string.Format(Messages.Invalid_syntax_0, s), "CPD-3401", K.Syntax);

        internal static MathParserException InvalidSyntax(string s1, string s2) =>
            new(string.Format(Messages.Invalid_syntax_0_1, s1, s2), "CPD-3401", K.Syntax);

        internal static MathParserException UnexpectedDelimiter() =>
            new(Messages.Unexpected_delimiter, "CPD-5110", K.Syntax);

        internal static MathParserException InvalidNumberOfArguments() =>
            new(Messages.Invalid_number_of_arguments, "CPD-3302", K.Syntax);

        internal static MathParserException WrongArgumentCount(string name, int min, int max, int count)
        {
            var message = min == max
                ? string.Format(Messages.Function_0_takes_1_arguments_got_2, name, min, count)
                : count < min
                    ? string.Format(Messages.Function_0_needs_at_least_1_arguments_got_2, name, min, count)
                    : string.Format(Messages.Function_0_takes_at_most_1_arguments_got_2, name, max, count);
            return new(message, count < min ? "CPD-3307" : "CPD-3308", K.Syntax);
        }

        internal static MathParserException EmptyArgument(int index, string name) =>
            new(string.Format(Messages.Argument_0_of_1_is_empty, index, name), "CPD-3311", K.Syntax);

        internal static MathParserException DirectiveInBlock() =>
            new(Messages.Directives_are_not_allowed_inside_command_blocks, "CPD-3405", K.Syntax);

        internal static MathParserException BuiltInFunctionRedefined(string name) =>
            new(string.Format(Messages.Built_in_function_0_cannot_be_redefined, name), "CPD-3203", K.Syntax);

        internal static MathParserException ResultNotReal(string s) =>
            new(string.Format(Messages.The_result_is_not_a_real_number_0, s), "CPD-5417", K.Values);

        internal static MathParserException MissingFunctionParameter() =>
            new(Messages.Missing_parameter_in_function_definition, "CPD-3206", K.Syntax);

        internal static MathParserException MissingFunctionDelimiter() =>
            new(Messages.Missing_delimiter_in_function_definition, "CPD-5111", K.Syntax);

        internal static MathParserException InvalidFunctionToken(string name) =>
            new(string.Format(Messages.Invalid_token_in_function_definition_0, name), "CPD-3202", K.Syntax);

        internal static MathParserException CircularReference(string name) =>
            new(string.Format(Messages.Circular_reference_detected_for_function_0, name), "CPD-5306", K.Names);

        internal static MathParserException CircularMacroReference(string name) =>
            new(string.Format(Messages.Circular_reference_detected_for_macro_0, name), "CPD-3317", K.Structure);

        internal static MathParserException InvalidFunctionDefinition() =>
            new(Messages.Invalid_function_definition_exception, "CPD-3202", K.Syntax);

        internal static MathParserException ArgumentOutOfRange(string function) =>
            new(string.Format(Messages.Argument_out_of_range_for_0_x, function), "CPD-5418", K.Values);

        internal static MathParserException ConditionEmpty() =>
            new(Messages.Condition_cannot_be_empty, "CPD-5201", K.Structure);

        internal static MathParserException ConditionNotInitialized() =>
            new(Messages.Condition_block_not_initialized_with_if, "CPD-3105", K.Structure);

        internal static MathParserException DuplicateElse() =>
            new(Messages.Duplicate_else_in_condition_block, "CPD-5202", K.Structure);

        internal static MathParserException ElseIfAfterElse() =>
            new(Messages.else_if_is_not_allowed_after_else_in_condition_block, "CPD-5203", K.Structure);

        internal static MathParserException NestingTooDeep(int maxDepth) =>
            new(string.Format(Messages.Blocks_are_nested_too_deeply_0, maxDepth), "CPD-5204", K.Structure);

        internal static MathParserException InvalidForHeader() =>
            new(Messages.Invalid_for_loop_header, "CPD-5121", K.Syntax);

        internal static MathParserException ConditionComplex() =>
            new(Messages.Condition_cannot_evaluate_to_a_complex_number, "CPD-5419", K.Values);

        internal static MathParserException ConditionResultInvalid(string s) =>
            new(string.Format(Messages.Condition_result_is_invalid_0, s), "CPD-5420", K.Values);

        internal static MathParserException UnknownCharacterName(string name, string known) =>
            new(string.Format(Messages.Unknown_character_name_0_for_chr, name, known), "CPD-3208", K.Values);

        internal static MathParserException InvalidJson(string detail) =>
            new(string.Format(Messages.Invalid_JSON_0, detail), "CPD-3209", K.Values);

        internal static MathParserException JsonCannotIndexNonArray(int index) =>
            new(string.Format(Messages.Json_cannot_index_non_array_0, index), "CPD-3209", K.Values);

        internal static MathParserException JsonIndexOutOfRange(int index) =>
            new(string.Format(Messages.Json_index_out_of_range_0, index), "CPD-3209", K.Values);

        internal static MathParserException JsonCannotAccessProperty(string name) =>
            new(string.Format(Messages.Json_cannot_access_property_0, name), "CPD-3209", K.Values);

        internal static MathParserException JsonPropertyNotFound(string name) =>
            new(string.Format(Messages.Json_property_0_not_found, name), "CPD-3209", K.Values);

        internal static MathParserException JsonInvalidArrayIndex(string text) =>
            new(string.Format(Messages.Json_invalid_array_index_0, text), "CPD-3209", K.Values);

        internal static MathParserException StringFunctionArguments() =>
            new(Messages.Invalid_number_of_arguments, "CPD-3302", K.Syntax);

        internal static MathParserException UnterminatedStringLiteral() =>
            new(Messages.String_literal_not_closed, "CPD-3211", K.Syntax);

        internal static MathParserException StringNameIsFunction(string name) =>
            new(string.Format(Messages.String_name_0_is_a_string_function, name), "CPD-3212", K.Names) { Name = name };

        internal static MathParserException TableRowOutOfRange(string who, int index, int max) =>
            new(string.Format(Messages.Table_0_row_1_out_of_range_2, who, index, max), "CPD-3214", K.Values);

        internal static MathParserException TableColumnOutOfRange(string who, int index, int max) =>
            new(string.Format(Messages.Table_0_column_1_out_of_range_2, who, index, max), "CPD-3214", K.Values);

        internal static MathParserException TableIndexNotWhole(string text) =>
            new(string.Format(Messages.Table_index_0_must_be_a_single_whole_number, text), "CPD-3214", K.Values);

        internal static MathParserException StringNameNeedsStringValue(string name) =>
            new(string.Format(Messages.Name_0_ends_with_dollar_and_needs_a_string_or_table, name), "CPD-3201", K.Syntax);

        internal static MathParserException StringNameNeedsDollar(string name) =>
            new(string.Format(Messages.String_name_0_must_end_with_dollar, name), "CPD-3217", K.Names);

        internal static MathParserException TableTooSmall(string who) =>
            new(string.Format(Messages.Table_0_needs_a_row_and_a_column, who), "CPD-3214", K.Values);

        internal static MathParserException TableCellNotNumber(int row, int column, string text) =>
            new(string.Format(Messages.Table_cell_0_1_is_not_a_number_2, row, column, text), "CPD-3215", K.Values);

        internal static MathParserException TableUsedAsString(string what, bool isName = false) =>
            new(string.Format(Messages.Table_0_cannot_be_used_as_a_string, what), "CPD-3216", K.Values) { Name = isName ? what : null };

        internal static MathParserException TextInMath(string what) =>
            new(string.Format(Messages.Text_0_cannot_be_used_in_math, what), "CPD-3218", K.Syntax);

        internal static MathParserException InvalidTypeComparison() =>
            new(Messages.Invalid_type_comparison, "CPD-3219", K.Syntax);

        internal static MathParserException EvalTextNotAllowed(string text) =>
            new(string.Format(Messages.Eval_cannot_run_the_text_0, text), "CPD-3220", K.Syntax);

        internal static MathParserException EvalNeedsText(string argument) =>
            new(string.Format(Messages.Eval_needs_a_text_not_0, argument), "CPD-3220", K.Syntax);

        internal static MathParserException EvalInText(string text) =>
            new(string.Format(Messages.Eval_cannot_be_used_in_text_0, text), "CPD-3220", K.Syntax);

        internal static MathParserException RawNotAllowed() =>
            new(Messages.Raw_can_only_insert_text, "CPD-3221", K.Syntax);

        internal static MathParserException EvalJoinsNumber(string text) =>
            new(string.Format(Messages.Eval_joins_number_0, text), "CPD-3220", K.Syntax);

        internal static MathParserException ClassNeedsText() =>
            new(Messages.Class_needs_text, "CPD-3302", K.Values);

        internal static MathParserException JsComplex() =>
            new(Messages.Js_complex_needs_units, "CPD-3222", K.Values);

        internal static MathParserException JsMixedUnits(string first, string other) =>
            new(string.Format(Messages.Js_different_units_0_and_1, first.Length == 0 ? "-" : first, other.Length == 0 ? "-" : other), "CPD-3222", K.Values);

        internal static MathParserException JsFormatNeedsUnits(string format) =>
            new(string.Format(Messages.Js_format_0_needs_units, format), "CPD-3601", K.Syntax);

        internal static MathParserException JsInfinity() =>
            new(Messages.Js_infinity, "CPD-3222", K.Values);

        internal static MathParserException StringTagName() =>
            new(Messages.A_string_cannot_give_a_tag_name, "CPD-3223", K.Values);

        internal static MathParserException NameNeedsTextType(string name) =>
            new(string.Format(Messages.Name_0_needs_TYPE_X_or_TYPE_T, name), "CPD-3401", K.Syntax);

        internal static MathParserException NameNeedsDollar(string name, char type) =>
            new(string.Format(Messages.Name_0_must_end_with_dollar_for_TYPE_1, name, type), "CPD-3201", K.Syntax);

        internal static MathParserException NotATable(string what, bool isName = false) =>
            new(string.Format(Messages.String_0_is_not_a_table, what), "CPD-3216", K.Values) { Name = isName ? what : null };

        internal static MathParserException MacroNameIsStringFunction(string name) =>
            new(string.Format(Messages.Macro_name_0_is_a_string_function, name), "CPD-2214", K.Structure);

        internal static MathParserException UndefinedMacro(string s) =>
            new(string.Format(Messages.Macro_not_defined_0, s), "CPD-3303", K.Names) { Name = s };

        internal static MathParserException RequiredParameterAfterOptional(string name) =>
            new(string.Format(Messages.Required_parameter_after_optional_0, name), "CPD-3207", K.Syntax);

        internal static MathParserException UnknownKeywordArgument(string name) =>
            new(string.Format(Messages.Unknown_keyword_argument_0, name), "CPD-3315", K.Names);

        internal static MathParserException DuplicateArgument(string name) =>
            new(string.Format(Messages.Duplicate_argument_0, name), "CPD-5112", K.Syntax);

        internal static MathParserException MissingMapItem(string s) =>
            new(string.Format(Messages.Missing_0_in_surface_map_command, s), "CPD-5113", K.Syntax);

        internal static MathParserException MissingMapDelimiter(char delimiter, string script) =>
            new(string.Format(Messages.Missing_delimiter_0_in_surface_map_command_1, delimiter, script), "CPD-3406", K.Syntax);

        internal static MathParserException MissingPlotDelimiter(char delimiter, string script) =>
            new(string.Format(Messages.Missing_delimiter_0_in_plot_command, delimiter, script), "CPD-3406", K.Syntax);

        internal static MathParserException MissingPlotItem(string item, string script) =>
            new(string.Format(Messages.Missing_0_in_plot_command_1, item, script), "CPD-5113", K.Syntax);

        internal static MathParserException MultiplePlotDelimiters(string script) =>
            new(string.Format(Messages.More_than_one_delimiter_in_plot_command, script), "CPD-5120", K.Syntax);

        internal static MathParserException PlotLimitsIdentical() =>
            new(Messages.The_limits_of_plot_area_are_identical, "CPD-5421", K.Values);

        internal static MathParserException ErrorWritingPngFile(string path) =>
            new(string.Format(Messages.Error_writing_a_png_file_to_0, path), "CPD-5701", K.Values);

        internal static MathParserException ErrorWritingSvgFile(string path) =>
            new(string.Format(Messages.Error_writing_a_svg_file_to_0, path), "CPD-5702", K.Values);

        internal static MathParserException ErrorConvertingPngToBase64() =>
            new(Messages.Error_converting_png_to_Base64, "CPD-5703", K.Values);

        internal static MathParserException InconsistentUnitsOperation(string ua, char op, string ub) =>
            new(string.Format(Messages.Inconsistent_units_0_1_2, ua, op, ub), "CPD-5422", K.Values);

        internal static MathParserException UnitsToComplexPower() =>
            new(Messages.Units_cannot_be_raised_to_complex_power, "CPD-5423", K.Values);

        internal static MathParserException CannotEvaluateRemainder(string ua, string ub) =>
            new(string.Format(Messages.Cannot_evaluate_remainder_0_1_The_denominator_must_be_unitless, ua, ub), "CPD-5424", K.Values);

        internal static MathParserException MissingVectorOpeningBracket() =>
            new(Messages.Missing_vector_opening_bracket, "CPD-3104", K.Syntax);

        internal static MathParserException BracketMismatch() =>
            new(Messages.Bracket_mismatch, "CPD-5114", K.Syntax);

        internal static MathParserException IndexOutOfRange(string index) =>
            new(string.Format(Messages.Index_out_of_range_0, index), "CPD-5501", K.Values);

        internal static MathParserException CannotAssignVectorToScalar() =>
            new(Messages.Cannot_assign_vector_to_scalar, "CPD-5502", K.Values);

        internal static MathParserException MissingVectorClosingBracket() =>
            new(Messages.Missing_vector_closing_bracket, "CPD-3103", K.Syntax);

        internal static MathParserException MustBeScalar(Items item) =>
            new(ItemToString(item) + Messages._must_be_scalar, "CPD-5503", K.Values);

        internal static MathParserException MustBeReal(Items item) =>
            new(ItemToString(item) + Messages._must_be_real, "CPD-5504", K.Values);

        internal static MathParserException MustBePositiveInteger(Items item) =>
            new(ItemToString(item) + Messages._must_be_positive_integer, "CPD-5505", K.Values);

        internal static MathParserException MustBeMatrix(Items item) =>
            new(ItemToString(item) + Messages._must_be_matrix, "CPD-5506", K.Values);

        internal static MathParserException MustBeVector(Items item) =>
            new(ItemToString(item) + Messages._must_be_vector, "CPD-5507", K.Values);

        internal static MathParserException StepCannotBeZero() =>
            new(Messages.Step_cannot_be_zero, "CPD-5508", K.Values);

        internal static MathParserException VectorSizeLimit() =>
            new(string.Format(Messages.Vector_size_cannot_exceed_0, Vector.MaxLength), "CPD-5509", K.Values);

        internal static MathParserException CrossProductVectorDimensions() =>
            new(Messages.Cross_product_is_definedonly_for_vectors_with_2_and_3_elements, "CPD-5510", K.Values);

        internal static MathParserException ComplexNumberInRealMode() =>
            new ComplexInRealModeException(Messages.Complex_numbers_are_not_supported_outside_of_complex_mode);

        internal static MathParserException ComplexVariableInRealMode(string name) =>
            new ComplexInRealModeException(string.Format(Messages.Complex_variable_0_is_not_supported_outside_of_complex_mode, name));

        internal static MathParserException ComplexFunctionInRealMode(string name) =>
            new ComplexInRealModeException(string.Format(Messages.Function_0_with_complex_values_is_not_supported_outside_of_complex_mode, name));

        internal static MathParserException FunctionOnlyRealMode(string name) =>
            new(string.Format(Messages.Function_0_is_not_defined_in_complex_mode, name), "CPD-5511", K.Values);

        internal static MathParserException MatrixDimensions() =>
            new(Messages.Matrix_dimensions_do_not_match, "CPD-5512", K.Values);

        internal static MathParserException MatrixNotSquare() =>
            new(Messages.Matrix_must_be_square, "CPD-5513", K.Values);

        internal static MathParserException InvalidLpNormArgument() =>
            new(Messages.The_Lp_norm_argument_must_be_p_ge_1, "CPD-5514", K.Values);

        internal static MathParserException MatrixMustBeSymmetric() =>
            new(Messages.Matrix_must_be_symmetric, "CPD-5515", K.Values);

        internal static MathParserException MatrixNotPositiveDefinite() =>
            new(Messages.Matrix_is_not_positive_definite, "CPD-5516", K.Values);

        internal static MathParserException MatrixSingular() =>
            new(Messages.Matrix_is_singular, "CPD-5517", K.Values);

        internal static MathParserException MatrixCloseToSingular() =>
            new(Messages.Matrix_is_singular_or_close_to_singular, "CPD-5518", K.Values);

        internal static MathParserException ComplexVectorsAndMatricesNotSupported() =>
            new(Messages.Vectors_and_matrices_are_not_supported_in_complex_mode, "CPD-5519", K.Values);

        internal static MathParserException CannotInterpolateWithNonScalarValue() =>
            new(Messages.Cannot_interpolate_with_non_scalar_value, "CPD-5520", K.Values);

        internal static MathParserException JacobiFailed() =>
            new(Messages.Jacobi_iteration_failed, "CPD-5521", K.Values);

        internal static MathParserException InvalidOperand(string value) =>
            new(string.Format(Messages.Invalid_operand_0, value), "CPD-5522", K.Values);

        internal static MathParserException InvalidArgument(string value) =>
            new(string.Format(Messages.Invalid_argument_0, value), "CPD-5523", K.Values);

        internal static MathParserException ArgumentNotEigenvalue(string value) =>
            new(string.Format(Messages.The_argument_is_not_an_eigenvalue_0, value), "CPD-5524", K.Values);

        internal static MathParserException QLAlgorithmFailed() =>
            new(Messages.The_QL_algorithm_failed_to_converge, "CPD-5525", K.Values);

        internal static MathParserException MatirixSizeLimit() =>
            new(string.Format(Messages.Matrix_size_cannot_exceed_0, Matrix.MaxSize), "CPD-5526", K.Values);

        internal static MathParserException EmbeddedDataSizeLimit() =>
            new(string.Format(Messages.Embedded_data_cannot_exceed_0_MB, ExpressionParser.MaxEmbeddedDataSize / (1024 * 1024)), "CPD-5527", K.Values);

        internal static MathParserException DatagridSizeLimit() =>
            new(string.Format(Messages.Datagrid_size_cannot_exceed_0_cells, UiDto.MaxSize), "CPD-5528", K.Values);

        internal static MathParserException MatrixNotHigh() =>
            new(Messages.The_number_of_matrix_rows_must_be_greater_than_or_equal_to_the_number_of_columns, "CPD-5529", K.Values);

        internal static MathParserException FunctionDefinitionInSolver() =>
            new(Messages.Function_definition_not_allowed_in_solver_block, "CPD-5115", K.Syntax);

        internal static MathParserException InvalidFormatString(string s) =>
            new(string.Format(Messages.Invalid_format_string_0, s), "CPD-3601", K.Syntax);

        internal static MathParserException VariableNotMatrix(string name) =>
            new(string.Format(Messages.The_variable_is_not_a_matrix_0, name), "CPD-5530", K.Values);

        internal static MathParserException FileNotFound(string path) =>
            new(string.Format(Messages.File_not_found_0, path), "CPD-5704", K.Values);

        internal static MathParserException MissingFileName() =>
            new(Messages.Missing_file_name, "CPD-5116", K.Syntax);

        internal static MathParserException InvalidType(char type) =>
            new(string.Format(Messages.Invalid_type_0, type), "CPD-5117", K.Syntax);

        internal static MathParserException PathNotFound(string path) =>
            new(string.Format(Messages.Path_not_found_0, path), "CPD-5705", K.Values);

        internal static MathParserException FileFormatNotSupported(string ext) =>
            new(string.Format(Messages.ThisFileFormatIsNotSupported0, ext), "CPD-5706", K.Values);

        internal static MathParserException MustBeHpMatrix(Items item) =>
            new(ItemToString(item) + Messages.MustBeHpMatrix, "CPD-5531", K.Values);

        internal static MathParserException MustBeHpVector(Items item) =>
             new(ItemToString(item) + Messages.MustBeHpVector, "CPD-5532", K.Values);

        internal static MathParserException MatrixOneOrTwoRows() =>
            new(Messages.TheInputMatrixForFFTMustHaveOneRowForRealAndTwoRowsForComplexData, "CPD-5533", K.Values);
        internal static MathParserException MissingMatrixIndex(string matrix) =>
            new(string.Format(Messages.MissingMatrixIndexIn0, matrix), "CPD-5118", K.Syntax);

        internal static MathParserException CounterMustBeASingleVariableName() =>
            new(Messages.CounterMustBeASingleVariableName, "CPD-3406", K.Syntax);

        internal static MathParserException InvalidNumberOfIndexes() =>
            new(Messages.InvalidNumberOfIndexes, "CPD-5119", K.Syntax);

        internal static MathParserException InfiniteLoop(int maxCount) =>
            new(string.Format(Messages.PossiblyInfiniteLoopDetected, maxCount), "CPD-5903", K.Values);

        internal static MathParserException CannotModifyConstant(string name) =>
            new(string.Format(Messages.CannotModifyConstant, name), "CPD-3409", K.Names);
    }
}