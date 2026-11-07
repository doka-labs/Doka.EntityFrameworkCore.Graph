global using System;
global using System.Collections.Generic;
global using System.Collections.Immutable;
global using System.Data;

// WHY: The shared execution policy is linked into every executable test assembly.
global using System.Globalization;
global using System.IO;
global using System.Linq;
global using System.Reflection;
global using System.Threading;
global using System.Threading.Tasks;
global using BenchmarkDotNet.Attributes;
global using BenchmarkDotNet.Configs;
global using BenchmarkDotNet.Running;
global using BenchmarkDotNet.Validators;
global using Doka.EntityFrameworkCore.Graph.Benchmarks;
global using Microsoft.Data.Sqlite;
global using Microsoft.EntityFrameworkCore;
global using Xunit;
global using Microsoft.EntityFrameworkCore.Infrastructure;
global using Microsoft.EntityFrameworkCore.Metadata;
