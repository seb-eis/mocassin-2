// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;

namespace Mocassin.Cli.Evaluate;

/// <summary>Safe, non-evaluating conjunction filter for <c>--where</c>.</summary>
internal sealed class WhereExpression
{
    private readonly List<Clause> clauses;

    private WhereExpression(List<Clause> clauses)
    {
        this.clauses = clauses;
    }

    public static bool TryParse(string? expression, out WhereExpression? result, out string? error)
    {
        result = null;
        error = null;
        if (expression is null)
        {
            result = new WhereExpression([]);
            return true;
        }

        if (string.IsNullOrWhiteSpace(expression))
        {
            error = "The --where expression must not be empty or whitespace.";
            return false;
        }

        var tokens = Tokenize(expression, out error);
        if (tokens is null)
        {
            return false;
        }

        var parsed = new List<Clause>();
        var index = 0;
        while (index < tokens.Count)
        {
            if (IsConjunction(tokens[index]))
            {
                error = $"The --where expression has an unexpected conjunction near '{tokens[index].Text}'.";
                return false;
            }

            if (index + 2 >= tokens.Count ||
                tokens[index].Kind != TokenKind.Word ||
                tokens[index + 1].Kind != TokenKind.Operator ||
                tokens[index + 2].Kind is TokenKind.And or TokenKind.Operator)
            {
                error = $"Invalid --where clause near '{tokens[index].Text}'.";
                return false;
            }

            var field = tokens[index].Text;
            var op = tokens[index + 1].Text;
            var valueToken = tokens[index + 2];
            index += 3;
            if (!TryBuildClause(field, op, valueToken, out var clause, out error))
            {
                return false;
            }

            parsed.Add(clause!);
            if (index == tokens.Count)
            {
                break;
            }

            if (!IsConjunction(tokens[index]))
            {
                error = $"Expected '&&' or 'and' before '{tokens[index].Text}' in --where.";
                return false;
            }

            index++;
            if (index >= tokens.Count)
            {
                error = "The --where expression must not end with a conjunction.";
                return false;
            }

            if (IsConjunction(tokens[index]))
            {
                error = $"The --where expression has repeated conjunctions near '{tokens[index].Text}'.";
                return false;
            }
        }

        if (parsed.Count == 0)
        {
            error = "The --where expression contains no clauses.";
            return false;
        }

        result = new WhereExpression(parsed);
        return true;
    }

    public bool Matches(JobInfo job)
    {
        foreach (var clause in clauses)
        {
            if (!clause.Matches(job))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsConjunction(Token token) =>
        token.Kind == TokenKind.And ||
        token.Kind == TokenKind.Word && string.Equals(token.Text, "and", StringComparison.Ordinal);

    private static bool TryBuildClause(
        string field,
        string op,
        Token value,
        out Clause? clause,
        out string? error)
    {
        clause = null;
        error = null;
        switch (field)
        {
            case "kind":
                {
                    if (op is not ("=" or "!="))
                    {
                        return Fail($"Operator '{op}' is not valid for field 'kind'.", out error);
                    }

                    if (value.Kind == TokenKind.Operator || value.Text is not ("kmc" or "mmc"))
                    {
                        return Fail($"Invalid kind value '{value.Text}'.", out error);
                    }

                    clause = new Clause(field, op, value.Text, null);
                    return true;
                }

            case "status":
                {
                    if (op is not ("=" or "!="))
                    {
                        return Fail($"Operator '{op}' is not valid for field 'status'.", out error);
                    }

                    if (!ResultStatusValues.TryParse(value.Text, out _))
                    {
                        return Fail($"Invalid status value '{value.Text}'.", out error);
                    }

                    clause = new Clause(field, op, value.Text, null);
                    return true;
                }

            case "collection":
            case "config":
                {
                    if (op is not ("=" or "!="))
                    {
                        return Fail($"Operator '{op}' is not valid for field '{field}'.", out error);
                    }

                    clause = new Clause(field, op, value.Text, null);
                    return true;
                }

            case "temperature":
            case "field":
                {
                    if (value.Kind != TokenKind.Word ||
                        !double.TryParse(value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                        !double.IsFinite(number))
                    {
                        return Fail($"Field '{field}' requires a finite numeric value.", out error);
                    }

                    if (op is not ("=" or "!=" or "<" or "<=" or ">" or ">="))
                    {
                        return Fail($"Operator '{op}' is not valid for field '{field}'.", out error);
                    }

                    clause = new Clause(field, op, null, number);
                    return true;
                }

            default:
                return Fail($"Unknown --where field '{field}'.", out error);
        }
    }

    private static bool Fail(string message, out string? error)
    {
        error = message;
        return false;
    }

    private static List<Token>? Tokenize(string expression, out string? error)
    {
        error = null;
        var tokens = new List<Token>();
        var index = 0;
        while (index < expression.Length)
        {
            var current = expression[index];
            if (char.IsWhiteSpace(current))
            {
                index++;
                continue;
            }

            if (current == '&' && index + 1 < expression.Length && expression[index + 1] == '&')
            {
                tokens.Add(new Token(TokenKind.And, "&&"));
                index += 2;
                continue;
            }

            if (current is '<' or '>' or '=' or '!')
            {
                var start = index;
                index++;
                if (index < expression.Length && expression[index] == '=' &&
                    (current is '<' or '>' or '!'))
                {
                    index++;
                }

                var op = expression[start..index];
                if (op is not ("=" or "!=" or "<" or "<=" or ">" or ">="))
                {
                    error = $"Invalid --where operator '{op}'.";
                    return null;
                }

                tokens.Add(new Token(TokenKind.Operator, op));
                continue;
            }

            if (current == '"')
            {
                index++;
                var text = new System.Text.StringBuilder();
                var closed = false;
                while (index < expression.Length)
                {
                    var character = expression[index++];
                    if (character == '\\')
                    {
                        if (index >= expression.Length)
                        {
                            error = "Unterminated escape in --where string value.";
                            return null;
                        }

                        var escaped = expression[index++];
                        if (escaped is not ('"' or '\\'))
                        {
                            error = $"Unsupported escape '\\{escaped}' in --where string value.";
                            return null;
                        }

                        text.Append(escaped);
                        continue;
                    }

                    if (character == '"')
                    {
                        closed = true;
                        break;
                    }

                    text.Append(character);
                }

                if (!closed)
                {
                    error = "Unterminated quoted string in --where.";
                    return null;
                }

                tokens.Add(new Token(TokenKind.Quoted, text.ToString()));
                continue;
            }

            var wordStart = index;
            while (index < expression.Length &&
                   !char.IsWhiteSpace(expression[index]) &&
                   expression[index] is not ('<' or '>' or '=' or '!' or '&' or '"'))
            {
                index++;
            }

            if (index == wordStart)
            {
                error = $"Unexpected character '{expression[index]}' in --where.";
                return null;
            }

            var word = expression[wordStart..index];
            tokens.Add(new Token(TokenKind.Word, word));
        }

        return tokens;
    }

    private enum TokenKind
    {
        Word,
        Quoted,
        Operator,
        And,
    }

    private sealed record Token(TokenKind Kind, string Text);

    private sealed record Clause(string Field, string Operator, string? Text, double? Number)
    {
        public bool Matches(JobInfo job)
        {
            switch (Field)
            {
                case "kind":
                    {
                        var actual = job.Kind == SimulationKind.Mmc ? "mmc" : "kmc";
                        return Operator == "=" ? actual == Text : actual != Text;
                    }

                case "status":
                    {
                        var actual = job.Result is { } result ? ResultStatusValues.ToWire(result.Status) : null;
                        return Operator == "=" ? actual == Text : actual != Text;
                    }

                case "collection":
                    return Operator == "=" ? job.CollectionName == Text : job.CollectionName != Text;

                case "config":
                    return Operator == "=" ? job.ConfigName == Text : job.ConfigName != Text;

                case "temperature":
                    return Compare(job.TemperatureK, Number!.Value);

                case "field":
                    return Compare(job.ElectricFieldVm, Number!.Value);

                default:
                    return false;
            }
        }

        private bool Compare(double actual, double expected) => Operator switch
        {
            "=" => actual == expected,
            "!=" => actual != expected,
            "<" => actual < expected,
            "<=" => actual <= expected,
            ">" => actual > expected,
            ">=" => actual >= expected,
            _ => false,
        };
    }
}
